using System.Net.Http.Json;
using Chrono.Workbench.Persistence;
using FluentAssertions;
using Npgsql;
using Xunit;

namespace Chrono.Workbench.Test;

public sealed partial class FormulaApiTest
{
    [Fact]
    public async Task DiamondRunsBranchesConcurrentlyAndRecoversAfterCoalescedEdits()
    {
        var source = await ImportAsync("Load");
        var basis = await CreateAsync("basis", $"{source.FormulaName} + 1");
        var ratio = await CreateAsync("ratio", "basis");
        await ReviseAsync(ratio, "basis / basis");
        var scaled = await CreateAsync("scaled", "basis * 3");
        var total = await CreateAsync("total", "ratio + scaled");
        string windowUrl = await FollowAsync(total.SeriesId);

        (await RunAsync()).Should().BeTrue();
        // Both workers must reach COPY while the other is still staging. Neither
        // a duplicate claim nor the fan-in can start until they finish.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using (var connection = await Database.OpenConnectionAsync())
        await using (var transaction = await connection.BeginTransactionAsync())
        {
            await using var gate = new NpgsqlCommand("LOCK TABLE time_series_point IN SHARE MODE", connection, transaction);
            await gate.ExecuteNonQueryAsync();
            var runner = new CalculationRunner(Database);
            var branches = Task.WhenAll(runner.RunOnceAsync(timeout.Token), runner.RunOnceAsync(timeout.Token));
            await WaitForPointLocksAsync("RowExclusiveLock", 2, timeout.Token);
            (await runner.RunOnceAsync(timeout.Token)).Should().BeFalse();
            await transaction.CommitAsync();
            (await branches).Should().Equal(true, true);
        }
        (await RunAsync()).Should().BeTrue();
        var initial = await ReadTotalAsync("Current", 7);
        var firstRatio = await FindAsync("ratio");

        // A bad input invalidates both arms, but only the division fails.
        await SourceVersion.PublishAsync(Client, source.Id, source.CurrentVersionId!.Value,
            "Correction", "2024-01-01T00:00:00Z,-1");
        (await ReadTotalAsync("Recalculating", 7)).Should().Be(initial);
        (await RunAsync()).Should().BeTrue();
        (await Task.WhenAll(RunAsync(), RunAsync())).Should().Equal(true, true);
        (await RunAsync()).Should().BeFalse();
        (await FindAsync("scaled")).Freshness.Should().Be("Current");
        (await FindAsync("ratio")).Freshness.Should().Be("Failed");
        (await FindAsync("ratio")).CurrentVersionId.Should().Be(firstRatio.CurrentVersionId);
        var blocked = (await Client.GetFromJsonAsync<Status>(total.StatusUrl))!;
        blocked.Detail.Should().Contain("ratio");
        (await ReadTotalAsync("Stale", 7)).Should().Be(initial);

        // A queued ancestor edit supersedes the old failure immediately, while
        // the failed node still has the same local revision and input pointers.
        await ReviseAsync(basis, $"{source.FormulaName} + 2");
        (await FindAsync("ratio")).Freshness.Should().Be("Recalculating");
        (await ReadTotalAsync("Recalculating", 7)).Should().Be(initial);
        await ReviseAsync(basis, $"{source.FormulaName} + 3");
        var last = await ReviseAsync(basis, $"{source.FormulaName} + 4");
        (await RunAsync()).Should().BeTrue();
        var latestBasis = await FindAsync("basis");
        var origin = await OriginAsync(basis.SeriesId, latestBasis.CurrentVersionId!.Value);
        origin.RevisionNumber.Should().Be(3);
        origin.FormulaRevisionId.Should().Be(last.DesiredFormulaRevisionId);
        (await RunAsync()).Should().BeTrue();
        (await ReadTotalAsync("Recalculating", 7)).Should().Be(initial);
        (await RunAsync()).Should().BeTrue();
        (await RunAsync()).Should().BeTrue();
        (await RunAsync()).Should().BeFalse();

        Guid refreshed = await ReadTotalAsync("Current", 10);
        var result = await OriginAsync(total.SeriesId, refreshed);
        result.RevisionNumber.Should().Be(2);
        var currentRatio = await FindAsync("ratio");
        result.Inputs.Should().BeEquivalentTo(new[] { Version(currentRatio), Version(await FindAsync("scaled")) });
        var before = await OriginAsync(ratio.SeriesId, firstRatio.CurrentVersionId!.Value);
        var after = await OriginAsync(ratio.SeriesId, currentRatio.CurrentVersionId!.Value);
        after.PayloadHash.Should().Be(before.PayloadHash);
        after.VersionId.Should().NotBe(before.VersionId);
        after.Inputs.Should().Equal(Version(latestBasis));

        async Task<Guid> ReadTotalAsync(string freshness, double expected)
        {
            var window = (await Client.GetFromJsonAsync<SheetWindow>(windowUrl))!;
            var column = window.Columns.Single();
            column.Freshness.Should().Be(freshness);
            window.Rows.Single().Values[column.Id].Should().Be(expected);
            return column.ResolvedVersionId!.Value;
        }
    }

    [Fact]
    public async Task ChangedInputDuringCalculationOnlyPublishesTheLatestOriginOnce()
    {
        var source = await ImportAsync("Load");
        Guid original = source.CurrentVersionId!.Value;
        Guid changed = await SourceVersion.PublishAsync(Client, source.Id, original,
            "Correction", "2024-01-01T00:00:00Z,5");
        var output = await CreateAsync("output", source.FormulaName);

        // Stage a restore before gating point writes. Its publication only needs
        // to read those points, so it can advance the input during worker COPY.
        var imports = new SourceImports(Database);
        var restore = new SourceUpdate(source.Id, "Restore", changed, original);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var pending = await imports.ReserveUpdateAsync(Guid.NewGuid(), restore, timeout.Token);
        long count = await imports.CompletePayloadAsync(pending.NewPayloadId!.Value, restore, 0, timeout.Token);

        await using var connection = await Database.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var gate = new NpgsqlCommand("LOCK TABLE time_series_point IN SHARE MODE", connection, transaction);
        await gate.ExecuteNonQueryAsync();
        var runner = new CalculationRunner(Database);
        var running = runner.RunOnceAsync(timeout.Token);
        await WaitForPointLocksAsync("RowExclusiveLock", 1, timeout.Token);
        await imports.FinishUploadAsync(pending.AttemptId, count, timeout.Token);
        var restored = await ImportCsv.WaitAsync(Client,
            new ImportCsv.Receipt(pending.AttemptId, $"/api/v1/attempts/{pending.AttemptId}"));
        restored.Status.Should().Be("Succeeded");
        await transaction.CommitAsync();
        (await running).Should().BeTrue();
        (await FindAsync("output")).CurrentVersionId.Should().BeNull();
        await using var check = Database.CreateCommand("""
            SELECT a.status FROM publication_attempt a
            JOIN attempt_dependency d ON d.attempt_id = a.id
            LEFT JOIN point_payload p ON p.attempt_id = a.id
            WHERE a.series_id = $1 AND d.input_version_id = $2 AND p.id IS NULL
            """);
        check.Parameters.AddWithValue(output.SeriesId);
        check.Parameters.AddWithValue(changed);
        (await check.ExecuteScalarAsync()).Should().Be("Superseded");

        (await Task.WhenAll(RunAsync(), RunAsync())).Should().BeEquivalentTo(new[] { true, false });
        var origin = await OriginAsync(output.SeriesId, (await FindAsync("output")).CurrentVersionId!.Value);
        origin.RevisionNumber.Should().Be(1);
        origin.Inputs.Should().Equal(new FormulaInputVersion(source.Id, restored.VersionId!.Value, source.FormulaName));
    }

    [Fact]
    public async Task EvaluatorChangeCancelsBlockedInputReadAndBindsTheNewSemantics()
    {
        var source = await ImportAsync("Load");
        var output = await CreateAsync("output", source.FormulaName);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await using var connection = await Database.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var gate = new NpgsqlCommand("LOCK TABLE time_series_point IN ACCESS EXCLUSIVE MODE", connection, transaction);
        await gate.ExecuteNonQueryAsync();
        var running = new CalculationRunner(Database).RunOnceAsync(timeout.Token);
        await WaitForPointLocksAsync("AccessShareLock", 1, timeout.Token);
        await using var change = Database.CreateCommand("UPDATE workspace SET evaluator_version = 2");
        await change.ExecuteNonQueryAsync(timeout.Token);
        // The outstanding SELECT must be cancelled without releasing the gate.
        await WaitForPointLocksAsync("AccessShareLock", 0, timeout.Token);
        await transaction.CommitAsync();
        (await running).Should().BeTrue();
        await using var previous = Database.CreateCommand("SELECT status FROM publication_attempt WHERE evaluator_version = 1");
        (await previous.ExecuteScalarAsync()).Should().Be("Superseded");

        (await RunAsync()).Should().BeTrue();
        var origin = await OriginAsync(output.SeriesId, (await FindAsync("output")).CurrentVersionId!.Value);
        origin.EvaluatorVersion.Should().Be(2);
        origin.FormulaRevisionId.Should().Be(output.DesiredFormulaRevisionId);
        origin.Inputs.Should().Equal(Version(source));
    }

    private async Task<Receipt> ReviseAsync(Receipt target, string expression)
    {
        var (_, tag) = await OpenAsync(target.SeriesId);
        return (await EditAsync(target.SeriesId, expression, tag))!;
    }

    private async Task WaitForPointLocksAsync(string mode, int expected, CancellationToken token)
    {
        await using var blocked = Database.CreateCommand("""
            SELECT count(*) FROM pg_locks WHERE relation = 'time_series_point'::regclass
                AND database = (SELECT oid FROM pg_database WHERE datname = current_database())
                AND mode = $1 AND NOT granted
            """);
        blocked.Parameters.AddWithValue(mode);
        while ((long)(await blocked.ExecuteScalarAsync(token))! != expected)
            await Task.Delay(20, token);
    }
}
