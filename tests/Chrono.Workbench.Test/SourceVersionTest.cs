using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Chrono.Workbench.Persistence;
using FluentAssertions;
using Npgsql;
using Xunit;
using static Chrono.Workbench.Test.SourceVersion;

namespace Chrono.Workbench.Test;

[Collection("Workbench")]
public sealed class SourceVersionTest(WorkbenchFixture fixture)
{
    private const string Initial = "2024-01-01T00:00:00Z,0\n2024-01-01T02:00:00Z,2";
    private static readonly DateTime Midnight = new(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private readonly string _name = $"Meter {Guid.NewGuid():N}";
    private HttpClient Client => fixture.Client;

    [Fact]
    public async Task EachOperationPublishesACompleteVersionAndPreservesEarlierValues()
    {
        var (series, initial) = await ImportCsv.PublishAsync(Client, _name, Initial);
        Guid appended = await PublishAsync(Client, series, initial, "Append", """
            2024-01-01T06:00:00Z,6
            2024-01-01T05:00:00+01:00,4
            """);
        Guid corrected = await PublishAsync(Client, series, appended, "Correction", """
            2024-01-01T01:00:00Z,1
            2024-01-01T02:00:00Z,20
            2024-01-01T04:00:00Z,
            """);
        Guid replaced = await PublishAsync(Client, series, corrected, "Replacement", "2024-01-01T03:00:00Z,3");
        Guid restored = await PublishAsync(Client, series, replaced, "Restore", restoredFromVersionId: corrected);

        await AssertHistoryAsync(series, restored, replaced, corrected, appended, initial);
        await AssertPointsAsync(series, initial, (0, 0), (2, 2));
        await AssertPointsAsync(series, appended, (0, 0), (2, 2), (4, 4), (6, 6));
        await AssertPointsAsync(series, corrected, (0, 0), (1, 1), (2, 20), (6, 6));
        await AssertPointsAsync(series, replaced, (3, 3));
        await AssertPointsAsync(series, null, (0, 0), (1, 1), (2, 20), (6, 6));

        var history = new[] { initial, appended, corrected, replaced, restored };
        var operations = new[] { "Initial", "Append", "Correction", "Replacement", "Restore" };
        for (int i = 0; i < history.Length; i++)
        {
            var origin = await Client.GetFromJsonAsync<VersionOrigin>($"/api/v1/series/{series}/versions/{history[i]}");
            origin!.Operation.Should().Be(operations[i]);
            origin.RevisionNumber.Should().Be(i + 1);
            origin.PredecessorId.Should().Be(i == 0 ? null : history[i - 1]);
            origin.RestoredFromVersionId.Should().Be(history[i] == restored ? corrected : null);
        }
    }

    [Fact]
    public async Task CorrectionCanDeleteWholeBatchesAndStillPreserveUntouchedLaterRows()
    {
        string rows = string.Join('\n', Enumerable.Range(0, 5002).Select(i => $"{Midnight.AddHours(i):O},{i}"));
        var (series, initial) = await ImportCsv.PublishAsync(Client, _name, rows);
        string deletes = string.Join('\n', Enumerable.Range(0, 5000).Select(i => $"{Midnight.AddHours(i):O},"));
        Guid version = await PublishAsync(Client, series, initial, "Correction",
            $"{deletes}\n{Midnight.AddHours(5000):O},-1");

        await AssertPointsAsync(series, null, (5000, -1), (5001, 5001));
        var origin = await Client.GetFromJsonAsync<VersionOrigin>($"/api/v1/series/{series}/versions/{version}");
        origin!.PointCount.Should().Be(2);
        origin.MinAt.Should().Be(Midnight.AddHours(5000));
        origin.MaxAt.Should().Be(Midnight.AddHours(5001));
    }

    [Fact]
    public async Task EquivalentPayloadsDiscardTheCandidateAndKeepTheCurrentVersion()
    {
        var (series, initial) = await ImportCsv.PublishAsync(Client, _name, Initial);
        Guid changed = await PublishAsync(Client, series, initial, "Correction", "2024-01-01T02:00:00Z,5");
        Guid current = await PublishAsync(Client, series, changed, "Restore", restoredFromVersionId: initial);

        using var replacement = Request(series, current, "Replacement", """
            2024-01-01T03:00:00+01:00,2.00
            2024-01-01T00:00:00Z,-0
            """);
        using var correction = Request(series, current, "Correction", "2024-01-01T02:00:00Z,2");
        using var restore = Request(series, current, "Restore", restoredFromVersionId: initial);
        foreach (var request in new[] { replacement, correction, restore })
        {
            var receipt = await ImportCsv.SubmitAsync(Client, request);
            var attempt = await ImportCsv.WaitAsync(Client, receipt);
            await AssertDiscardedAsync(attempt, "NoChange");
        }
        await AssertHistoryAsync(series, current, changed, initial);
        await AssertPointsAsync(series, null, (0, 0), (2, 2));
    }

    [Theory]
    [InlineData("Append", "2024-01-01T03:00:00Z,3\n2024-01-01T01:00:00Z,1", "after")]
    [InlineData("Append", "2024-01-01T03:00:00+01:00,1", "after")]
    [InlineData("Correction", "2024-01-01T00:00:00Z,\n2024-01-01T02:00:00Z,", "at least one")]
    [InlineData("Correction", "2024-01-01T02:00:00Z,\n2024-01-01T03:00:00+01:00,2", "duplicate")]
    [InlineData("Correction", "2024-01-01T02:01:00Z,", "align")]
    [InlineData("Correction", "2024-01-01T02:00:00Z,NaN", "finite")]
    [InlineData("Replacement", "2024-01-01T02:00:00Z,", "finite")]
    [InlineData("Replacement", "2024-01-01T02:00:00.0000001Z,2", "microsecond")]
    public async Task InvalidEditLeavesCurrentAndHistoryIntact(string operation, string rows, string reason)
    {
        var (series, initial) = await ImportCsv.PublishAsync(Client, _name, Initial);
        using var request = Request(series, initial, operation, rows);
        var receipt = await ImportCsv.SubmitAsync(Client, request);
        var attempt = await ImportCsv.WaitAsync(Client, receipt);
        await AssertDiscardedAsync(attempt, "Failed");
        attempt.Detail.Should().ContainEquivalentOf(reason);
        await AssertHistoryAsync(series, initial);
        await AssertPointsAsync(series, null, (0, 0), (2, 2));
    }

    [Fact]
    public async Task CannotRestoreAnotherSourcesVersion()
    {
        var (series, initial) = await ImportCsv.PublishAsync(Client, _name, Initial);
        var other = await ImportCsv.PublishAsync(Client, _name + " other", "2024-01-01T00:00:00Z,8");
        using var request = Request(series, initial, "Restore", restoredFromVersionId: other.VersionId);
        await AssertProblemAsync(request, HttpStatusCode.UnprocessableEntity, "invalid_restore");
        await AssertHistoryAsync(series, initial);
    }

    [Fact]
    public async Task ConcurrentWritersCannotRebaseAndOnlyTheWinningPayloadBecomesVisible()
    {
        var (series, initial) = await ImportCsv.PublishAsync(Client, _name, Initial);
        const string left = "2024-01-01T03:00:00Z,3";
        const string right = "2024-01-01T04:00:00Z,4";
        Guid leftKey = Guid.NewGuid(), rightKey = Guid.NewGuid();
        using var first = Request(series, initial, "Append", left, key: leftKey);
        using var second = Request(series, initial, "Append", right, key: rightKey);

        // Hold the publication lock until both writers have staged complete payloads against the same base.
        await using var connection = await fixture.Database.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var gate = new NpgsqlCommand("SELECT id FROM workspace FOR NO KEY UPDATE", connection, transaction);
        await gate.ExecuteScalarAsync();
        var receipts = await Task.WhenAll(ImportCsv.SubmitAsync(Client, first), ImportCsv.SubmitAsync(Client, second));
        foreach (var receipt in receipts)
        {
            var pending = await Client.GetFromJsonAsync<ImportCsv.Attempt>(receipt.StatusUrl);
            pending!.Status.Should().Be("Running");
            pending.VersionId.Should().BeNull();
        }
        await AssertHistoryAsync(series, initial);
        await AssertPointsAsync(series, null, (0, 0), (2, 2));
        await transaction.CommitAsync();

        var attempts = await Task.WhenAll(receipts.Select(r => ImportCsv.WaitAsync(Client, r)));
        var winner = attempts.Should().ContainSingle(a => a.Status == "Succeeded").Which;
        var loser = attempts.Single(a => a.AttemptId != winner.AttemptId);
        await AssertDiscardedAsync(loser, "Superseded");
        bool leftWon = winner.AttemptId == receipts[0].AttemptId;
        int hour = leftWon ? 3 : 4;
        await AssertPointsAsync(series, null, (0, 0), (2, 2), (hour, hour));

        using var retry = Request(series, initial, "Append", leftWon ? left : right, key: leftWon ? leftKey : rightKey);
        (await ImportCsv.SubmitAsync(Client, retry)).AttemptId.Should().Be(winner.AttemptId);
        using var stale = Request(series, initial, "Append", left);
        await AssertProblemAsync(stale, HttpStatusCode.Conflict, "stale_base");
        await AssertHistoryAsync(series, winner.VersionId!.Value, initial);
    }

    private async Task AssertPointsAsync(Guid series, Guid? version, params (int Hour, double Value)[] points)
    {
        var page = await Client.GetFromJsonAsync<SheetWindow>(
            $"/api/v1/series/{series}/window?version={version?.ToString() ?? "current"}");
        page!.Rows.Select(row => (row.At, row.Values[series])).Should()
            .Equal(points.Select(p => (Midnight.AddHours(p.Hour), p.Value)));
    }

    private async Task AssertHistoryAsync(Guid series, params Guid[] newestFirst)
    {
        var item = await Client.GetFromJsonAsync<SeriesSummary>($"/api/v1/series/{series}");
        item!.CurrentVersionId.Should().Be(newestFirst[0]);
        var page = await Client.GetFromJsonAsync<JsonElement>($"/api/v1/series/{series}/versions");
        page.GetProperty("items").EnumerateArray().Select(v => v.GetProperty("versionId").GetGuid())
            .Should().Equal(newestFirst);
    }

    private async Task AssertDiscardedAsync(ImportCsv.Attempt attempt, string status)
    {
        attempt.Status.Should().Be(status, "the attempt reported {0}", attempt.Detail);
        attempt.VersionId.Should().BeNull();
        await using var query = fixture.Database.CreateCommand("""
            SELECT EXISTS (SELECT FROM point_payload WHERE attempt_id = $1)
                OR EXISTS (SELECT FROM source_import WHERE attempt_id = $1)
            """);
        query.Parameters.AddWithValue(attempt.AttemptId);
        (await query.ExecuteScalarAsync()).Should().Be(false);
    }

    private async Task AssertProblemAsync(HttpRequestMessage request, HttpStatusCode status, string code)
    {
        using var response = await Client.SendAsync(request);
        response.StatusCode.Should().Be(status);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("code").GetString().Should().Be(code);
    }
}
