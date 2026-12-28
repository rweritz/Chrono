using Chrono.TimeSeries.Formulas;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Chrono.TimeSeries;
using Npgsql;
using NpgsqlTypes;

namespace Chrono.Workbench.Persistence;

public sealed partial class CalculationRunner(NpgsqlDataSource database, ILogger<CalculationRunner>? logger = null)
{
    private sealed record Claim(Guid AttemptId, Guid PayloadId, Guid SeriesId, string CanonicalJson,
        string Policy, Granularity Period, Dictionary<Guid, Guid> Inputs, string TargetHash,
        Guid Owner, Guid FormulaRevisionId, int RetryCount, string? TraceParent)
    {
        public long Start { get; } = Stopwatch.GetTimestamp();
    }

    // One iteration consumes at most one eligible target, including an attempt
    // which subsequently fails or is superseded. No transaction spans evaluation.
    public async Task<bool> RunOnceAsync(CancellationToken token)
    {
        var started = DateTimeOffset.UtcNow;
        var claim = await ClaimAsync(token);
        if (claim is null)
            return false;

        using var run = CalculationTelemetry.Resume("calculation.run", claim.TraceParent, started);
        var versions = string.Join(",", claim.Inputs.Select(input => $"{input.Key}={input.Value}"));
        run?.SetTag("chrono.attempt.id", claim.AttemptId.ToString())
            .SetTag("chrono.series.id", claim.SeriesId.ToString())
            .SetTag("chrono.revision.id", claim.FormulaRevisionId.ToString())
            .SetTag("chrono.inputs", versions)
            .SetTag("chrono.retry", claim.RetryCount)
            .AddEvent(new ActivityEvent("dependencies.bound"));
        logger?.LogInformation(
            "Running attempt {AttemptId} series {SeriesId} revision {RevisionId} inputs {InputVersions} retry {Retry}",
            claim.AttemptId, claim.SeriesId, claim.FormulaRevisionId, versions, claim.RetryCount);
        if (claim.RetryCount > 0)
            CalculationTelemetry.Retries.Add(1, new KeyValuePair<string, object?>("mode", "automatic"));

        // Limit the whole calculation, including database I/O and every input page.
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(TimeSpan.FromMinutes(10));
        try
        {
            PointPayload.Summary? summary;
            using (CalculationTelemetry.Traces.StartActivity("calculation.stage"))
                summary = await StageWhileCurrentAsync(claim, budget.Token);
            await FinishAsync(claim, run, summary, null, budget.Token);
        }
        catch (FormulaException ex)
        {
            await FinishAsync(claim, run, null, ex.Diagnostic, CancellationToken.None);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            await FinishAsync(claim, run, null, null, CancellationToken.None, cancelled: true);
            throw;
        }
        catch (OperationCanceledException) when (budget.IsCancellationRequested)
        {
            await FinishAsync(claim, run, null,
                new FormulaDiagnostic("The calculation exceeded its execution budget.", 0, 0), CancellationToken.None, transient: true);
        }
        catch
        {
            await FinishAsync(claim, run, null,
                new FormulaDiagnostic("The worker could not complete this calculation.", 0, 0), CancellationToken.None, transient: true);
        }
        return true;
    }

    private async Task<Claim?> ClaimAsync(CancellationToken token)
    {
        await using var connection = await database.OpenConnectionAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await WorkbenchDatabase.LockWorkspaceAsync(connection, transaction, token);
        await using var command = new NpgsqlCommand("""
            WITH target AS (
                SELECT * FROM eligible_calculation ORDER BY series_id LIMIT 1
            ), attempt AS (
                INSERT INTO publication_attempt
                    (id, series_id, formula_revision_id, evaluator_version, target_hash, status, operation,
                     lease_owner, lease_expires_at, retry_count, created_at)
                SELECT $1, series_id, formula_revision_id, evaluator_version, target_hash, 'Running', 'Calculation',
                       $3, clock_timestamp() + $4, retry_count + (next_retry_at IS NOT NULL)::int, clock_timestamp()
                FROM target RETURNING id, retry_count
            ), inputs AS (
                INSERT INTO attempt_dependency (attempt_id, input_series_id, input_version_id)
                SELECT a.id, pair.key::uuid, pair.value::uuid
                FROM attempt a, target t, jsonb_each_text(t.inputs) pair
            ), payload AS (
                INSERT INTO point_payload (id, attempt_id) SELECT $2, id FROM attempt
            )
            SELECT t.series_id, r.canonical_json, r.missing_value_policy, s.period, t.inputs::text, t.target_hash,
                   t.formula_revision_id, a.retry_count, signal.trace_parent
            FROM target t CROSS JOIN attempt a
            JOIN time_series s ON s.id = t.series_id
            JOIN formula_revision r ON r.id = t.formula_revision_id
            LEFT JOIN calculation_signal signal ON signal.series_id = t.series_id
            """, connection, transaction);
        Guid attemptId = Guid.NewGuid(), payloadId = Guid.NewGuid(), owner = Guid.NewGuid();
        command.Parameters.AddWithValue(attemptId);
        command.Parameters.AddWithValue(payloadId);
        command.Parameters.AddWithValue(owner);
        command.Parameters.AddWithValue(LeaseDuration);
        Claim claim;
        await using (var reader = await command.ExecuteReaderAsync(token))
        {
            if (!await reader.ReadAsync(token))
                return null;
            claim = new Claim(attemptId, payloadId, reader.GetGuid(0), reader.GetString(1), reader.GetString(2),
                Enum.Parse<Granularity>(reader.GetString(3)), JsonSerializer.Deserialize<Dictionary<Guid, Guid>>(reader.GetString(4))!,
                reader.GetString(5), owner, reader.GetGuid(6), reader.GetInt32(7),
                reader.IsDBNull(8) ? null : reader.GetString(8));
        }
        await transaction.CommitAsync(token);
        return claim;
    }

    private async Task<PointPayload.Summary?> StageWhileCurrentAsync(Claim claim, CancellationToken token)
    {
        using var stage = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var monitor = new CancellationTokenSource();
        var watch = WatchTargetAsync(claim, stage, monitor.Token);
        try
        {
            return await StageAsync(claim, stage.Token);
        }
        catch (OperationCanceledException) when (stage.IsCancellationRequested && !token.IsCancellationRequested)
        {
            return null; // Superseded target or lost lease. Finish rechecks ownership.
        }
        finally
        {
            await monitor.CancelAsync();
            await watch;
        }
    }

    private static readonly TimeSpan LeaseDuration = TimeSpan.FromSeconds(30);

    // A changed upstream definition may leave all direct version IDs intact
    // until its calculation finishes. Check readiness as well as the target.
    private async Task WatchTargetAsync(Claim claim, CancellationTokenSource stage, CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(token))
            {
                try
                {
                    if (await RenewAsync(claim, token))
                        continue;
                    await stage.CancelAsync();
                    return;
                }
                catch (NpgsqlException)
                {
                    if (token.IsCancellationRequested)
                        return;
                    // A missed heartbeat is recoverable. Retry on the next tick.
                    // An expired lease cannot be renewed or pass publication.
                    logger?.LogWarning("Attempt {AttemptId} lease renewal failed", claim.AttemptId);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private async Task<bool> RenewAsync(Claim claim, CancellationToken token)
    {
        await using var command = database.CreateCommand("""
            UPDATE publication_attempt a SET lease_expires_at = clock_timestamp() + $5
            FROM calculation_state c
            WHERE a.id = $1 AND a.lease_owner = $4 AND a.status = 'Running'
              AND a.lease_expires_at > clock_timestamp()
              AND c.ready AND c.attempt_id = a.id AND c.target_hash = $2 AND c.series_id = $3
            RETURNING true
            """);
        command.Parameters.AddWithValue(claim.AttemptId);
        command.Parameters.AddWithValue(claim.TargetHash);
        command.Parameters.AddWithValue(claim.SeriesId);
        command.Parameters.AddWithValue(claim.Owner);
        command.Parameters.AddWithValue(LeaseDuration);
        return await command.ExecuteScalarAsync(token) is true;
    }

    private async Task<PointPayload.Summary> StageAsync(Claim claim, CancellationToken token)
    {
        var batch = new List<(DateTime At, double Value)>(PointPayload.BatchSize);
        long count = 0;
        DateTime previous = default;
        var plan = FormulaEngine.Restore(claim.CanonicalJson, FormulaData.ParsePolicy(claim.Policy));
        var source = new FormulaData(database, claim.Inputs);
        await foreach (var point in FormulaEngine.EvaluateAsync(plan, source, cancellationToken: token))
        {
            var at = point.Timestamp.UtcDateTime;
            if (!double.IsFinite(point.Value) || at.Ticks % TimeSpan.TicksPerMicrosecond != 0 ||
                !PeriodGrid.IsAligned(at, claim.Period) || (count > 0 && at <= previous))
                throw new FormulaException(new("Invalid calculated point.", 0, 0, at));

            previous = at;
            count++;
            batch.Add((at, point.Value));
            if (batch.Count == PointPayload.BatchSize)
            {
                await PointPayload.CopyAsync(database, claim.PayloadId, batch, token);
                batch.Clear();
            }
        }
        if (batch.Count > 0)
            await PointPayload.CopyAsync(database, claim.PayloadId, batch, token);

        if (count == 0)
            throw new FormulaException(new("The calculation produced no points.", 0, 0));
        var summary = await PointPayload.SummarizeAsync(database, claim.AttemptId, token);
        if (count != summary.Count)
            throw new InvalidDataException("The private calculation is incomplete.");
        return summary;
    }

    private async Task FinishAsync(Claim claim, Activity? run, PointPayload.Summary? summary, FormulaDiagnostic? error,
        CancellationToken token, bool transient = false, bool cancelled = false)
    {
        using var publication = CalculationTelemetry.Traces.StartActivity("calculation.publish");
        await using var connection = await database.OpenConnectionAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await WorkbenchDatabase.LockWorkspaceAsync(connection, transaction, token);

        await using var guard = new NpgsqlCommand("""
            SELECT c.ready AND c.freshness = 'Recalculating' AND c.attempt_id = a.id
                AND c.target_hash = $3 AND a.target_hash = $3
                AND c.formula_revision_id = a.formula_revision_id
                AND c.evaluator_version = a.evaluator_version
                AND c.inputs = (SELECT jsonb_object_agg(input_series_id, input_version_id)
                                FROM attempt_dependency WHERE attempt_id = a.id)
            FROM publication_attempt a
            LEFT JOIN calculation_state c ON c.series_id = a.series_id
            WHERE a.id = $1 AND a.series_id = $2 AND a.status = 'Running'
              AND a.lease_owner = $4 AND a.lease_expires_at > clock_timestamp()
            FOR UPDATE OF a
            """, connection, transaction);
        guard.Parameters.AddWithValue(claim.AttemptId);
        guard.Parameters.AddWithValue(claim.SeriesId);
        guard.Parameters.AddWithValue(claim.TargetHash);
        guard.Parameters.AddWithValue(claim.Owner);
        var eligible = await guard.ExecuteScalarAsync(token);
        if (eligible is null)
        {
            // Lost ownership or already committed despite a lost response.
            RecordOutcome(claim, run, "LostLease");
            return;
        }

        if (eligible is true && summary is not null)
        {
            if (!await PublishAsync(connection, transaction, claim, summary, token))
            {
                RecordOutcome(claim, run, "LostLease");
                return;
            }
        }
        else
        {
            if (eligible is not true)
                error = null;
            await using var discard = new NpgsqlCommand("""
                UPDATE publication_attempt
                SET status = $2, detail = $3, error_at = $4, error_start = $5, error_length = $6,
                    next_retry_at = CASE WHEN $7 THEN clock_timestamp() + CASE retry_count
                        WHEN 0 THEN interval '5 seconds'
                        WHEN 1 THEN interval '30 seconds'
                        WHEN 2 THEN interval '120 seconds' END END
                WHERE id = $1 AND lease_owner = $8 AND lease_expires_at > clock_timestamp()
                """, connection, transaction);
            discard.Parameters.AddWithValue(claim.AttemptId);
            discard.Parameters.AddWithValue(error is null ? "Superseded" : "Failed");
            discard.Parameters.AddWithValue(NpgsqlDbType.Text, (object?)error?.Message ?? DBNull.Value);
            discard.Parameters.AddWithValue(NpgsqlDbType.TimestampTz, (object?)error?.At ?? DBNull.Value);
            discard.Parameters.AddWithValue(NpgsqlDbType.Integer, transient ? DBNull.Value : (object?)error?.Start ?? DBNull.Value);
            discard.Parameters.AddWithValue(NpgsqlDbType.Integer, transient ? DBNull.Value : (object?)error?.Length ?? DBNull.Value);
            discard.Parameters.AddWithValue(transient && error is not null);
            discard.Parameters.AddWithValue(claim.Owner);
            if (await discard.ExecuteNonQueryAsync(token) == 0)
            {
                RecordOutcome(claim, run, "LostLease");
                return;
            }
        }
        await transaction.CommitAsync(token);
        string outcome = cancelled ? "Cancelled" : eligible is not true ? "Superseded" :
            summary is not null ? "Published" : error is null ? "Superseded" :
            transient && claim.RetryCount < 3 ? "RetryScheduled" : "Failed";
        RecordOutcome(claim, run, outcome, transient);
        // Keep cascading deletes out of the workspace lock. A crash here leaves
        // a terminal attempt that reconciliation can safely finish cleaning.
        if (eligible is not true || summary is null)
        {
            try
            {
                await RemoveCandidatesAsync(claim.AttemptId, token, connection);
            }
            catch (NpgsqlException)
            {
                logger?.LogWarning("Attempt {AttemptId} cleanup deferred", claim.AttemptId);
            }
        }
    }

    private void RecordOutcome(Claim claim, Activity? run, string outcome, bool transient = false)
    {
        run?.SetTag("chrono.outcome", outcome);
        var label = new KeyValuePair<string, object?>("outcome", outcome);
        CalculationTelemetry.Completed.Add(1, label);
        double duration = Stopwatch.GetElapsedTime(claim.Start).TotalSeconds;
        CalculationTelemetry.Duration.Record(duration, label);
        string? failure = outcome switch
        {
            "LostLease" => "Lease",
            "Failed" or "RetryScheduled" => transient ? "Transient" : "Formula",
            _ => null
        };
        if (failure is not null)
        {
            run?.SetStatus(ActivityStatusCode.Error).SetTag("chrono.failure", failure);
            CalculationTelemetry.Failures.Add(1, new KeyValuePair<string, object?>("category", failure));
        }
        logger?.Log(failure is null ? LogLevel.Information : LogLevel.Warning,
            "Attempt {AttemptId} series {SeriesId} revision {RevisionId} retry {Retry} {Outcome} " +
            "after {DurationSeconds}s category {Category}",
            claim.AttemptId, claim.SeriesId, claim.FormulaRevisionId, claim.RetryCount, outcome, duration, failure);
    }

    private static async Task<bool> PublishAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        Claim claim, PointPayload.Summary summary, CancellationToken token)
    {
        await using var publish = new NpgsqlCommand("""
            INSERT INTO time_series_version
                (id, series_id, revision_number, operation, attempt_id, point_payload_id,
                 point_count, min_at, max_at, payload_hash, formula_revision_id, evaluator_version, target_hash)
            SELECT @version, a.series_id, coalesce(v.revision_number, 0) + 1, 'Calculation', a.id, @payload,
                   @count, @first, @last, @hash, a.formula_revision_id, a.evaluator_version, a.target_hash
            FROM publication_attempt a JOIN time_series s ON s.id = a.series_id
            LEFT JOIN time_series_version v ON v.id = s.current_version_id
            WHERE a.id = @attempt;
            INSERT INTO version_dependency (version_id, input_series_id, input_version_id)
            SELECT @version, input_series_id, input_version_id FROM attempt_dependency WHERE attempt_id = @attempt;
            UPDATE time_series SET current_version_id = @version WHERE id = @series;
            """, connection, transaction);
        publish.Parameters.AddWithValue("version", Guid.NewGuid());
        publish.Parameters.AddWithValue("attempt", claim.AttemptId);
        publish.Parameters.AddWithValue("series", claim.SeriesId);
        publish.Parameters.AddWithValue("payload", claim.PayloadId);
        publish.Parameters.AddWithValue("count", summary.Count);
        publish.Parameters.AddWithValue("first", summary.First);
        publish.Parameters.AddWithValue("last", summary.Last);
        publish.Parameters.AddWithValue("hash", summary.Hash);
        if (await publish.ExecuteNonQueryAsync(token) != 2 + claim.Inputs.Count)
            throw new InvalidDataException("Incomplete calculation origin.");

        await CalculationTelemetry.SignalAsync(connection, claim.SeriesId, false, token);
        await using var fence = new NpgsqlCommand("""
            UPDATE publication_attempt SET status = 'Succeeded'
            WHERE id = $1 AND lease_owner = $2 AND lease_expires_at > clock_timestamp()
            """, connection, transaction);
        fence.Parameters.AddWithValue(claim.AttemptId);
        fence.Parameters.AddWithValue(claim.Owner);
        return await fence.ExecuteNonQueryAsync(token) == 1;
    }
}
