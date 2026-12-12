using System.Text.Json;
using Chrono.TimeSeries;
using Npgsql;
using NpgsqlTypes;

namespace Chrono.Workbench.Persistence;

public sealed class CalculationRunner(NpgsqlDataSource database)
{
    private sealed record Claim(Guid AttemptId, Guid PayloadId, Guid SeriesId, string CanonicalJson,
        string Policy, Period Period, Dictionary<Guid, Guid> Inputs, string TargetHash);

    // One iteration consumes at most one eligible target, including an attempt
    // which subsequently fails or is superseded. No transaction spans evaluation.
    public async Task<bool> RunOnceAsync(CancellationToken token)
    {
        var claim = await ClaimAsync(token);
        if (claim is null)
            return false;

        // Limit the whole calculation, including database I/O and every input page.
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(TimeSpan.FromMinutes(10));
        try
        {
            var summary = await StageWhileCurrentAsync(claim, budget.Token);
            await FinishAsync(claim, summary, null, budget.Token);
        }
        catch (FormulaException ex)
        {
            await FinishAsync(claim, null, ex.Diagnostic, CancellationToken.None);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            await FinishAsync(claim, null, null, CancellationToken.None);
            throw;
        }
        catch (OperationCanceledException) when (budget.IsCancellationRequested)
        {
            await FinishAsync(claim, null,
                new FormulaDiagnostic("The calculation exceeded its execution budget.", 0, 0), CancellationToken.None);
        }
        catch
        {
            await FinishAsync(claim, null,
                new FormulaDiagnostic("The worker could not complete this calculation.", 0, 0), CancellationToken.None);
            throw;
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
                SELECT c.* FROM calculation_state c
                WHERE c.ready AND c.freshness = 'Recalculating'
                  AND NOT EXISTS (
                      SELECT FROM publication_attempt a
                      WHERE a.series_id = c.series_id AND a.status = 'Running')
                ORDER BY c.series_id LIMIT 1
            ), attempt AS (
                INSERT INTO publication_attempt
                    (id, series_id, formula_revision_id, evaluator_version, target_hash, status, operation)
                SELECT $1, series_id, formula_revision_id, evaluator_version, target_hash, 'Running', 'Calculation'
                FROM target RETURNING id
            ), inputs AS (
                INSERT INTO attempt_dependency (attempt_id, input_series_id, input_version_id)
                SELECT a.id, pair.key::uuid, pair.value::uuid
                FROM attempt a, target t, jsonb_each_text(t.inputs) pair
            ), payload AS (
                INSERT INTO point_payload (id, attempt_id) SELECT $2, id FROM attempt
            )
            SELECT t.series_id, r.canonical_json, r.missing_value_policy, s.period, t.inputs::text, t.target_hash
            FROM target t
            JOIN time_series s ON s.id = t.series_id
            JOIN formula_revision r ON r.id = t.formula_revision_id
            """, connection, transaction);
        Guid attemptId = Guid.NewGuid(), payloadId = Guid.NewGuid();
        command.Parameters.AddWithValue(attemptId);
        command.Parameters.AddWithValue(payloadId);
        Claim claim;
        await using (var reader = await command.ExecuteReaderAsync(token))
        {
            if (!await reader.ReadAsync(token))
                return null;
            claim = new Claim(attemptId, payloadId, reader.GetGuid(0), reader.GetString(1), reader.GetString(2),
                Enum.Parse<Period>(reader.GetString(3)), JsonSerializer.Deserialize<Dictionary<Guid, Guid>>(reader.GetString(4))!,
                reader.GetString(5));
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
            return null; // Only the target changed. Finish as Superseded without a failure diagnostic.
        }
        finally
        {
            await monitor.CancelAsync();
            await watch;
        }
    }

    // A changed upstream definition may leave all direct version IDs intact
    // until its calculation finishes. Check readiness as well as the target.
    private async Task WatchTargetAsync(Claim claim, CancellationTokenSource stage, CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(token))
            {
                await using var command = database.CreateCommand("""
                    SELECT ready AND attempt_id = $1 AND target_hash = $2
                    FROM calculation_state WHERE series_id = $3
                    """);
                command.Parameters.AddWithValue(claim.AttemptId);
                command.Parameters.AddWithValue(claim.TargetHash);
                command.Parameters.AddWithValue(claim.SeriesId);
                if (await command.ExecuteScalarAsync(token) is not true)
                {
                    await stage.CancelAsync();
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (NpgsqlException)
        {
            // Cancellation is best effort. The locked publication check is authoritative.
        }
    }

    private async Task<PointPayload.Summary> StageAsync(Claim claim, CancellationToken token)
    {
        var batch = new List<(DateTime At, double Value)>(PointPayload.BatchSize);
        long count = 0;
        DateTime previous = default;
        await foreach (var inputs in FormulaData.ReadBatchesAsync(database, claim.Inputs, null, null, token))
        {
            foreach (var point in FormulaEngine.Evaluate(claim.CanonicalJson, inputs, claim.Policy, token))
            {
                if (!double.IsFinite(point.Value) || point.At.Kind != DateTimeKind.Utc ||
                    point.At.Ticks % TimeSpan.TicksPerMicrosecond != 0 ||
                    !PeriodGeometry.IsAligned(point.At, claim.Period) || (count > 0 && point.At <= previous))
                    throw new FormulaException(new("Invalid calculated point.", 0, 0, point.At));

                previous = point.At;
                count++;
                batch.Add((point.At, point.Value));
                if (batch.Count == PointPayload.BatchSize)
                {
                    await PointPayload.CopyAsync(database, claim.PayloadId, batch, token);
                    batch.Clear();
                }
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

    private async Task FinishAsync(Claim claim, PointPayload.Summary? summary, FormulaDiagnostic? error,
        CancellationToken token)
    {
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
            FOR UPDATE OF a
            """, connection, transaction);
        guard.Parameters.AddWithValue(claim.AttemptId);
        guard.Parameters.AddWithValue(claim.SeriesId);
        guard.Parameters.AddWithValue(claim.TargetHash);
        var eligible = await guard.ExecuteScalarAsync(token);
        if (eligible is null)
            return; // Already finalized, including a commit whose response was lost.

        if (eligible is true && summary is not null)
        {
            await PublishAsync(connection, transaction, claim, summary, token);
        }
        else
        {
            if (eligible is not true)
                error = null;
            await using var discard = new NpgsqlCommand("""
                WITH discarded AS (
                    UPDATE publication_attempt
                    SET status = $2, detail = $3, error_at = $4, error_start = $5, error_length = $6
                    WHERE id = $1 RETURNING id
                )
                DELETE FROM point_payload WHERE attempt_id IN (SELECT id FROM discarded)
                """, connection, transaction);
            discard.Parameters.AddWithValue(claim.AttemptId);
            discard.Parameters.AddWithValue(error is null ? "Superseded" : "Failed");
            discard.Parameters.AddWithValue(NpgsqlDbType.Text, (object?)error?.Message ?? DBNull.Value);
            discard.Parameters.AddWithValue(NpgsqlDbType.TimestampTz, (object?)error?.At ?? DBNull.Value);
            discard.Parameters.AddWithValue(NpgsqlDbType.Integer, (object?)error?.Start ?? DBNull.Value);
            discard.Parameters.AddWithValue(NpgsqlDbType.Integer, (object?)error?.Length ?? DBNull.Value);
            await discard.ExecuteNonQueryAsync(token);
        }
        await transaction.CommitAsync(token);
    }

    private static async Task PublishAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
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
            UPDATE publication_attempt SET status = 'Succeeded' WHERE id = @attempt;
            """, connection, transaction);
        publish.Parameters.AddWithValue("version", Guid.NewGuid());
        publish.Parameters.AddWithValue("attempt", claim.AttemptId);
        publish.Parameters.AddWithValue("series", claim.SeriesId);
        publish.Parameters.AddWithValue("payload", claim.PayloadId);
        publish.Parameters.AddWithValue("count", summary.Count);
        publish.Parameters.AddWithValue("first", summary.First);
        publish.Parameters.AddWithValue("last", summary.Last);
        publish.Parameters.AddWithValue("hash", summary.Hash);
        if (await publish.ExecuteNonQueryAsync(token) != 3 + claim.Inputs.Count)
            throw new InvalidDataException("Incomplete calculation origin.");
    }
}
