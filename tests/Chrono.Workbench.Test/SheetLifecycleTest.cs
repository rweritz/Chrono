using System.Net;
using System.Net.Http.Json;
using Chrono.Workbench.Persistence;
using FluentAssertions;
using Npgsql;
using Xunit;

namespace Chrono.Workbench.Test;

public sealed class SheetLifecycleTest : IClassFixture<WorkbenchFixture>
{
    private readonly WorkbenchFixture _fixture;
    private HttpClient Client => _fixture.Client;
    private const string Sheets = "/api/v1/sheets";

    public SheetLifecycleTest(WorkbenchFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task UpgradeDisambiguatesLegacyTitlesWithoutChangingSheetOrColumnIds()
    {
        await using var connection = await _fixture.Database.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        async Task ExecuteAsync(string sql)
        {
            await using var command = new NpgsqlCommand(sql, connection, transaction);
            await command.ExecuteNonQueryAsync();
        }
        async Task ApplyAsync(string file)
        {
            using var migration = new StreamReader(typeof(WorkbenchSchema).Assembly
                .GetManifestResourceStream($"Chrono.Workbench.Persistence.Migrations.{file}.sql")!);
            await ExecuteAsync(await migration.ReadToEndAsync());
        }

        // Build an isolated copy of the previous release, rolled back at test end.
        await ExecuteAsync("CREATE SCHEMA previous_release; SET LOCAL search_path TO previous_release");
        await ApplyAsync("001_first_data");
        await ApplyAsync("002_calculations");
        await ApplyAsync("003_versioning");
        await ApplyAsync("004_source_staging");
        await ExecuteAsync("""
            INSERT INTO calculation_sheet (id, workspace_id, title)
            SELECT gen_random_uuid(), w.id, t.title
            FROM workspace w CROSS JOIN (VALUES ('Sheet 1'), ('Sheet 1 (2)'), (repeat('x', 4000))) t(title);
            INSERT INTO time_series (id, display_name, formula_name, unit, period, alignment)
            VALUES (gen_random_uuid(), 'Power', 'power', 'kW', 'Hour', 'UTC');
            INSERT INTO sheet_column (id, sheet_id, position, series_id)
            SELECT gen_random_uuid(), s.id, 0, t.id FROM calculation_sheet s CROSS JOIN time_series t;
            CREATE TABLE prior_columns AS SELECT * FROM sheet_column;
            """);
        await ApplyAsync("007_sheet_library");
        await ApplyAsync("009_remove_units");
        await using var query = new NpgsqlCommand("""
            SELECT array_agg(title ORDER BY title), count(*) FILTER (WHERE revision = 2)
            FROM calculation_sheet s JOIN sheet_column c ON s.id = c.sheet_id
            JOIN prior_columns p ON p.id = c.id AND p.sheet_id = c.sheet_id AND p.series_id = c.series_id
                                  AND p.position = c.position AND p.selection = c.selection
            """, connection, transaction);
        await using var reader = await query.ExecuteReaderAsync();
        (await reader.ReadAsync()).Should().BeTrue();
        reader.GetFieldValue<string[]>(0).Should().BeEquivalentTo(
            new[] { "Sheet 1", "Sheet 1 (2)", "Sheet 1 (3)", new string('x', 200) });
        reader.GetInt64(1).Should().Be(2);
    }

    [Fact]
    public async Task IndependentLayoutsSurviveRestartAndConditionalDeletionLeavesHistoryReadable()
    {
        var (source, initial) = await ImportCsv.PublishAsync(Client, "Power", "2024-01-01T00:00:00Z,1");
        Guid current = await SourceVersion.PublishAsync(Client, source, initial, "Correction", "2024-01-01T00:00:00Z,2");
        var (first, firstTag) = await CreateSheetAsync("History");
        var (second, secondTag) = await CreateSheetAsync("Current");
        var pin = new SheetColumn(Guid.NewGuid(), source, "Pinned", initial);
        var follow = new SheetColumn(Guid.NewGuid(), source, "FollowCurrent");
        var comparison = first with { Title = "Comparison", Columns = [pin, follow] };
        var other = second with { Columns = [follow with { Id = Guid.NewGuid() }] };

        using var saved = await ChangeAsync(comparison, firstTag);
        saved.EnsureSuccessStatusCode();
        string tag = saved.Headers.ETag!.Tag;
        tag.Should().NotBe(firstTag);
        using var duplicate = await ChangeAsync(other with { Title = comparison.Title }, secondTag);
        duplicate.StatusCode.Should().Be(HttpStatusCode.Conflict);
        using var collision = await ChangeAsync(second with { Columns = [pin] }, secondTag);
        collision.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        using var independent = await ChangeAsync(other, secondTag);
        independent.EnsureSuccessStatusCode();

        await _fixture.RestartAsync();
        string url = $"{Sheets}/{first.Id}";
        (await Client.GetFromJsonAsync<SheetDefinition>(url))!.Should()
            .BeEquivalentTo(comparison, options => options.WithStrictOrdering());
        var page = (await Client.GetFromJsonAsync<SheetWindow>($"{url}/window"))!;
        page.Columns.Select(c => c.ResolvedVersionId).Should().Equal(initial, current);
        page.Rows.Single().Values[pin.Id].Should().Be(1);
        page.Rows.Single().Values[follow.Id].Should().Be(2);

        using var missing = await Client.DeleteAsync(url);
        missing.StatusCode.Should().Be(HttpStatusCode.PreconditionRequired);
        using var stale = await ChangeAsync(first, firstTag, delete: true);
        stale.StatusCode.Should().Be(HttpStatusCode.PreconditionFailed);
        using var deleted = await ChangeAsync(first, tag, delete: true);
        deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);
        using var gone = await Client.GetAsync(url);
        gone.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Client.GetFromJsonAsync<SheetSummary[]>(Sheets))!.Should().NotContain(s => s.Id == first.Id);
        (await Client.GetFromJsonAsync<SheetDefinition>($"{Sheets}/{second.Id}"))!.Should().BeEquivalentTo(other);
        var version = await Client.GetFromJsonAsync<VersionOrigin>($"/api/v1/series/{source}/versions/{current}");
        version!.PredecessorId.Should().Be(initial);
        var history = await Client.GetFromJsonAsync<SheetWindow>($"/api/v1/series/{source}/window?version={initial}");
        history!.Rows.Single().Values[source].Should().Be(1);
    }

    [Fact]
    public async Task ValidatesTitlesAndAllowsOnlyOneWriterPerRevision()
    {
        foreach (var title in new[] { " ", "Invalid\0", new string('a', 201) })
        {
            using var invalid = await Client.PostAsJsonAsync(Sheets, new { title });
            invalid.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        }
        var (sheet, tag) = await CreateSheetAsync("Race");
        using var duplicate = await Client.PostAsJsonAsync(Sheets, new { title = " Race " });
        duplicate.StatusCode.Should().Be(HttpStatusCode.Conflict);

        var results = await Task.WhenAll(ChangeAsync(sheet with { Title = "A" }, tag),
            ChangeAsync(sheet with { Title = "B" }, tag));
        using var saved = results.Single(r => r.StatusCode == HttpStatusCode.OK);
        using var rejected = results.Single(r => r.StatusCode == HttpStatusCode.PreconditionFailed);
        using var current = await Client.GetAsync($"{Sheets}/{sheet.Id}");
        current.Headers.ETag.Should().Be(saved.Headers.ETag);
        (await current.Content.ReadFromJsonAsync<SheetDefinition>()).Should()
            .BeEquivalentTo(await saved.Content.ReadFromJsonAsync<SheetDefinition>());
    }

    private async Task<(SheetDefinition Sheet, string Tag)> CreateSheetAsync(string title)
    {
        using var created = await Client.PostAsJsonAsync(Sheets, new { title });
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var sheet = (await created.Content.ReadFromJsonAsync<SheetDefinition>())!;
        sheet.Columns.Should().BeEmpty();
        created.Headers.Location!.OriginalString.Should().Be($"{Sheets}/{sheet.Id}");
        return (sheet, created.Headers.ETag!.Tag);
    }

    private async Task<HttpResponseMessage> ChangeAsync(SheetDefinition sheet, string tag, bool delete = false)
    {
        using var request = new HttpRequestMessage(delete ? HttpMethod.Delete : HttpMethod.Put, $"{Sheets}/{sheet.Id}");
        if (!delete)
            request.Content = JsonContent.Create(sheet);
        request.Headers.Add("If-Match", tag);
        return await Client.SendAsync(request);
    }
}
