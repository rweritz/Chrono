using System.Net;
using System.Net.Http.Json;
using Chrono.Workbench.Persistence;
using FluentAssertions;
using Npgsql;
using Xunit;

namespace Chrono.Workbench.Test;

public sealed partial class FormulaApiTest
{
    [Fact]
    public async Task RecoveryPreservesBackoffAndPriorResultsUntilThreeRetriesAreExhausted()
    {
        var source = await ImportAsync("Load");
        var target = await CreateAsync("target", source.FormulaName);
        var child = await CreateAsync("child", "target + 1");
        string windowUrl = await FollowAsync(child.SeriesId);
        (await RunAsync()).Should().BeTrue();
        (await RunAsync()).Should().BeTrue();
        var original = await StatusAsync(target);
        await ReviseAsync(target, $"{source.FormulaName} + 2");

        // Abort at COMMIT, after the new version, lineage and pointer were all written.
        await ExecuteAsync("""
            CREATE FUNCTION interrupt_commit() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                RAISE EXCEPTION 'private database diagnostic' USING ERRCODE = '40001';
            END;
            $$;
            CREATE CONSTRAINT TRIGGER interrupt AFTER INSERT ON time_series_version
                DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION interrupt_commit();
            """);
        foreach (var (index, delay) in new[] { 5, 30, 120 }.Index())
        {
            DateTime before = await DatabaseTimeAsync();
            (await RunAsync()).Should().BeTrue();
            var backingOff = await StatusAsync(target);
            backingOff.RetryCount.Should().Be(index);
            backingOff.Freshness.Should().Be("Recalculating");
            backingOff.AttemptStatus.Should().Be("Failed");
            backingOff.CanRetry.Should().BeFalse();
            backingOff.Detail.Should().NotContain("private");
            backingOff.CurrentVersionId.Should().Be(original.CurrentVersionId);
            backingOff.NextRetryAt!.Value.Should().BeOnOrAfter(before.AddSeconds(delay))
                .And.BeOnOrBefore((await DatabaseTimeAsync()).AddSeconds(delay));
            (await RetryAsync(target, backingOff.AttemptId)).Should().Be(HttpStatusCode.Conflict);

            // Exercise a full restart during the longer second delay.
            if (index == 1)
                await _fixture.RestartAsync();
            await new CalculationRunner(Database).ReconcileAsync(default);
            (await StatusAsync(target)).NextRetryAt.Should().Be(backingOff.NextRetryAt);
            (await RunAsync()).Should().BeFalse();
            (await StatusAsync(child)).Freshness.Should().Be("Recalculating");
            // Move just the due time instead of sleeping through production delays.
            await ExecuteAsync("UPDATE publication_attempt SET next_retry_at = now() WHERE id = $1", backingOff.AttemptId);
        }

        (await RunAsync()).Should().BeTrue();
        (await RunAsync()).Should().BeFalse();
        var batch = (await Client.GetFromJsonAsync<CalculationStatus[]>(
            $"/api/v1/series/statuses?ids={target.SeriesId},{child.SeriesId}"))!;
        var exhausted = batch.Single(s => s.SeriesId == target.SeriesId);
        exhausted.Freshness.Should().Be("Failed");
        exhausted.CanRetry.Should().BeTrue();
        exhausted.RetryCount.Should().Be(3);
        exhausted.NextRetryAt.Should().BeNull();
        exhausted.CurrentVersionId.Should().Be(original.CurrentVersionId);
        var blocked = batch.Single(s => s.SeriesId == child.SeriesId);
        blocked.Freshness.Should().Be("Stale");
        blocked.BlockingSeriesIds.Should().Equal(target.SeriesId);
        blocked.CanRetry.Should().BeFalse();
        (await RetryAsync(child, blocked.AttemptId)).Should().Be(HttpStatusCode.Conflict);
        (await RetryAsync(target, Guid.NewGuid())).Should().Be(HttpStatusCode.Conflict);
        var old = (await Client.GetFromJsonAsync<SheetWindow>(windowUrl))!;
        old.Columns.Single().UsingOlderVersion.Should().BeTrue();
        old.Rows.Single().Values.Values.Single().Should().Be(2);

        await ExecuteAsync("DROP TRIGGER interrupt ON time_series_version");
        var attempts = await Task.WhenAll(RetryAsync(target, exhausted.AttemptId), RetryAsync(target, exhausted.AttemptId));
        attempts.Should().BeEquivalentTo(new[] { HttpStatusCode.Accepted, HttpStatusCode.Conflict });
        (await StatusAsync(child)).Freshness.Should().Be("Recalculating");
        (await RunAsync()).Should().BeTrue();
        (await StatusAsync(target)).RetryCount.Should().Be(0);
        (await RunAsync()).Should().BeTrue();
        (await RunAsync()).Should().BeFalse();
        (await OriginAsync(target.SeriesId, (await StatusAsync(target)).CurrentVersionId!.Value)).RevisionNumber.Should().Be(2);
        var fresh = (await Client.GetFromJsonAsync<SheetWindow>(windowUrl))!;
        fresh.Rows.Single().Values.Values.Single().Should().Be(4);
    }

    [Fact]
    public async Task RecoveryRequiresExplicitRetryForFormulaFailureAndRejectsAnObsoleteAttempt()
    {
        var source = await ImportAsync("Load", "2024-01-01T00:00:00Z,0");
        var target = await CreateAsync("target", source.FormulaName);
        await ReviseAsync(target, $"{source.FormulaName} / {source.FormulaName}");
        (await RunAsync()).Should().BeTrue();
        var failure = await StatusAsync(target);
        failure.Freshness.Should().Be("Failed");
        failure.ErrorAt.Should().Be(Start);
        failure.NextRetryAt.Should().BeNull();
        (await RunAsync()).Should().BeFalse();
        (await RetryAsync(target, failure.AttemptId)).Should().Be(HttpStatusCode.Accepted);
        (await RunAsync()).Should().BeTrue();
        (await StatusAsync(target)).AttemptId.Should().NotBe(failure.AttemptId!.Value);
        (await RetryAsync(target, failure.AttemptId)).Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task RecoveryRenewsStagingLeaseFencesLateOwnerAndPreservesActiveAndPublishedPayloads()
    {
        var source = await ImportAsync("Load");
        var target = await CreateAsync("target", source.FormulaName);
        var imports = new SourceImports(Database);
        var update = new SourceUpdate(source.Id, "Restore", source.CurrentVersionId!.Value, source.CurrentVersionId);
        var active = await imports.ReserveUpdateAsync(Guid.NewGuid(), update, default);
        await imports.CompletePayloadAsync(active.NewPayloadId!.Value, update, 0, default);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var token = timeout.Token;
        await using var connection = await Database.OpenConnectionAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await using var gate = new NpgsqlCommand("LOCK TABLE time_series_point IN SHARE MODE", connection, transaction);
        await gate.ExecuteNonQueryAsync(token);
        var late = new CalculationRunner(Database).RunOnceAsync(token);
        await WaitForPointLocksAsync("RowExclusiveLock", 1, token);
        var attempt = (await StatusAsync(target)).AttemptId!.Value;
        await using var expiry = Database.CreateCommand("SELECT lease_expires_at FROM publication_attempt WHERE id = $1");
        expiry.Parameters.AddWithValue(attempt);
        DateTime first = (DateTime)(await expiry.ExecuteScalarAsync(token))!;
        while ((DateTime)(await expiry.ExecuteScalarAsync(token))! <= first)
            await Task.Delay(25, token);

        var replacement = new CalculationRunner(Database);
        var protectedWork = await replacement.ReconcileAsync(token);
        protectedWork.RemovedPayloads.Should().Be(0);
        protectedWork.ExpiredAttempts.Should().BeEmpty();
        await ExecuteAsync("UPDATE publication_attempt SET lease_owner = gen_random_uuid() WHERE id = $1", attempt);
        await transaction.CommitAsync(token);
        (await late).Should().BeTrue();
        (await StatusAsync(target)).CurrentVersionId.Should().BeNull();
        (await RunAsync()).Should().BeFalse("another owner still has the lease");

        await ExecuteAsync("UPDATE publication_attempt SET lease_expires_at = now() WHERE id = $1", attempt);
        var recovered = await replacement.ReconcileAsync(token);
        recovered.ExpiredAttempts.Should().Equal(attempt);
        recovered.RemovedPayloads.Should().Be(1);
        (await imports.GetAsync(attempt, token))!.Detail.Should().Contain("lease expired");
        await imports.FinishUploadAsync(active.AttemptId, 1, token);
        (await ImportCsv.WaitAsync(Client, new ImportCsv.Receipt(active.AttemptId, $"/api/v1/attempts/{active.AttemptId}")))
            .Status.Should().Be("NoChange");
        await AssertSinglePublicationAsync(target);
    }

    [Fact]
    public async Task RecoveryRollsBackWhenLeaseExpiresInsidePublication()
    {
        var source = await ImportAsync("Load");
        var target = await CreateAsync("target", source.FormulaName);
        // Force loss between the initial ownership check and the final pointer fence.
        await ExecuteAsync("""
            CREATE FUNCTION lose_lease() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                UPDATE publication_attempt SET lease_expires_at = clock_timestamp() WHERE id = NEW.attempt_id;
                RETURN NEW;
            END;
            $$;
            CREATE TRIGGER expire AFTER INSERT ON time_series_version FOR EACH ROW EXECUTE FUNCTION lose_lease();
            """);
        (await RunAsync()).Should().BeTrue();
        var interrupted = await StatusAsync(target);
        interrupted.CurrentVersionId.Should().BeNull();
        interrupted.AttemptStatus.Should().Be("Running");
        await ExecuteAsync("DROP TRIGGER expire ON time_series_version");
        // Reconciliation must claim the latest target, even if a revision was
        // saved while the original worker was unavailable.
        var latest = await ReviseAsync(target, $"{source.FormulaName} + 1");
        // The trigger's clock update was itself rolled back.
        await ExecuteAsync("UPDATE publication_attempt SET lease_expires_at = now() WHERE id = $1", interrupted.AttemptId);
        await new CalculationRunner(Database).ReconcileAsync(default);
        await AssertSinglePublicationAsync(target);
        var origin = await OriginAsync(target.SeriesId, (await StatusAsync(target)).CurrentVersionId!.Value);
        origin.FormulaRevisionId.Should().Be(latest.DesiredFormulaRevisionId);
    }

    [Fact]
    public async Task RecoveryDiscardsInterruptedSecondCopyAndRetriesCleanupWithoutLosingDiagnostics()
    {
        string rows = string.Join('\n', Enumerable.Range(0, 4100).Select(i => $"{Start.AddHours(i):O},{i}"));
        var source = await ImportAsync("Load", rows);
        var target = await CreateAsync("target", source.FormulaName);
        await ExecuteAsync("""
            CREATE SEQUENCE copy_batch;
            CREATE FUNCTION interrupt_copy() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF nextval('copy_batch') = 2 THEN RAISE EXCEPTION 'copy interrupted'; END IF;
                RETURN NULL;
            END;
            $$;
            CREATE TRIGGER interrupt BEFORE INSERT ON time_series_point FOR EACH STATEMENT EXECUTE FUNCTION interrupt_copy();
            CREATE FUNCTION interrupt_cleanup() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                RAISE EXCEPTION 'cleanup interrupted';
            END;
            $$;
            CREATE TRIGGER delay_cleanup BEFORE DELETE ON point_payload FOR EACH ROW EXECUTE FUNCTION interrupt_cleanup();
            """);
        (await RunAsync()).Should().BeTrue();
        var interrupted = await StatusAsync(target);
        interrupted.CurrentVersionId.Should().BeNull();
        interrupted.AttemptStatus.Should().Be("Failed");
        await using var partial = Database.CreateCommand("""
            SELECT count(*) FROM time_series_point p JOIN point_payload c ON c.id = p.point_payload_id
            WHERE c.attempt_id = $1
            """);
        partial.Parameters.AddWithValue(interrupted.AttemptId!.Value);
        (await partial.ExecuteScalarAsync()).Should().Be(4096L);
        await ExecuteAsync("DROP TRIGGER delay_cleanup ON point_payload");
        var runner = new CalculationRunner(Database);
        (await runner.ReconcileAsync(default)).RemovedPayloads.Should().Be(1);
        (await partial.ExecuteScalarAsync()).Should().Be(0L);
        (await StatusAsync(target)).Detail.Should().Be(interrupted.Detail);
        await ExecuteAsync("UPDATE publication_attempt SET next_retry_at = now() WHERE id = $1", interrupted.AttemptId);
        await AssertSinglePublicationAsync(target, 4100);
    }

    private async Task AssertSinglePublicationAsync(Receipt target, long count = 1)
    {
        var restarted = new CalculationRunner(Database);
        (await restarted.RunOnceAsync(default)).Should().BeTrue();
        (await restarted.ReconcileAsync(default)).RemovedPayloads.Should().Be(0);
        (await RunAsync()).Should().BeFalse();
        var current = await StatusAsync(target);
        current.Freshness.Should().Be("Current");
        var origin = await OriginAsync(target.SeriesId, current.CurrentVersionId!.Value);
        origin.RevisionNumber.Should().Be(1);
        origin.PointCount.Should().Be(count);
    }

    private async Task<DateTime> DatabaseTimeAsync()
    {
        await using var query = Database.CreateCommand("SELECT clock_timestamp()");
        return (DateTime)(await query.ExecuteScalarAsync())!;
    }

    private async Task ExecuteAsync(string sql, Guid? id = null)
    {
        await using var query = Database.CreateCommand(sql);
        if (id.HasValue)
            query.Parameters.AddWithValue(id.Value);
        await query.ExecuteNonQueryAsync();
    }

    private async Task<CalculationStatus> StatusAsync(Receipt target) =>
        (await Client.GetFromJsonAsync<CalculationStatus>(target.StatusUrl))!;

    private async Task<HttpStatusCode> RetryAsync(Receipt target, Guid? attemptId)
    {
        using var retry = await Client.PostAsync($"/api/v1/series/{target.SeriesId}/recalculation?attemptId={attemptId}", null);
        return retry.StatusCode;
    }
}
