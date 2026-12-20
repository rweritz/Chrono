using Chrono.TimeSeries.Formulas;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Chrono.Workbench.Persistence;
using FluentAssertions;
using Npgsql;
using Xunit;

namespace Chrono.Workbench.Test;

// Each test drives the entire durable worker queue, so it needs an isolated workspace.
public sealed partial class FormulaApiTest : IAsyncLifetime
{
    private readonly WorkbenchFixture _fixture = new();
    public Task InitializeAsync() => _fixture.InitializeAsync();
    public Task DisposeAsync() => _fixture.DisposeAsync();
    private HttpClient Client => _fixture.Client;
    private NpgsqlDataSource Database => _fixture.Database;
    private static readonly DateTime Start = new(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private const string OnePoint = "2024-01-01T00:00:00Z,1";

    private sealed record Library(SeriesSummary[] Items);
    private sealed record Receipt(Guid SeriesId, Guid DesiredFormulaRevisionId, Guid? CurrentVersionId,
        string Freshness, string StatusUrl, string Outcome);
    private sealed record Status(Guid SeriesId, Guid DesiredFormulaRevisionId, Guid? CurrentVersionId,
        string Freshness, string? Detail);

    [Fact]
    public async Task PreviewLimitsTheHalfOpenWindowAndDoesNotSaveWork()
    {
        string rows = string.Join('\n', Enumerable.Range(0, 503).Select(i => $"{Start.AddHours(i):O},{i}"));
        var source = await ImportAsync("Load", rows);
        var preview = await PreviewAsync(source.FormulaName, 1, 503);
        preview.Diagnostics.Should().BeEmpty();
        preview.Inputs.Should().Equal(Version(source));
        preview.Points.Should().Equal(Enumerable.Range(1, 500).Select(i => new FormulaPoint(Start.AddHours(i), i)));

        var narrow = await PreviewAsync(source.FormulaName, 501, 502);
        narrow.Points.Should().Equal(new FormulaPoint(Start.AddHours(501), 501));
        using var malformed = await Client.PostAsJsonAsync("/api/v1/formula-previews",
            new { expression = source.FormulaName, from = Start, to = Start });
        malformed.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await AssertNoDerivedWorkAsync();
    }

    [Fact]
    public async Task PreviewAndSaveAgreeOnSourceSpansAndRejectInvalidContractsBeforePersistence()
    {
        var load = await ImportAsync("Load");
        var price = await ImportAsync("Price", unit: "EUR");
        var daily = await ImportAsync("Daily", period: "Day");
        string left = load.FormulaName + " + ";
        foreach (string expression in new[] { left + "unknown", left + ")", left + price.FormulaName,
            left + daily.FormulaName, $"{load.FormulaName} * {load.FormulaName}", "42" })
        {
            var preview = await PreviewAsync(expression);
            preview.Points.Should().BeEmpty();
            var diagnostic = preview.Diagnostics.Should().ContainSingle().Which;
            diagnostic.Message.Should().NotBeNullOrEmpty();
            diagnostic.Start.Should().BeInRange(0, expression.Length);
            diagnostic.Length.Should().BeInRange(0, expression.Length - diagnostic.Start);
            if (expression.EndsWith("unknown"))
                expression.Substring(diagnostic.Start, diagnostic.Length).Should().Be("unknown");

            using var invalid = await CreateRequestAsync("bad", expression, Guid.NewGuid());
            invalid.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
            invalid.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
            var problem = await invalid.Content.ReadFromJsonAsync<JsonElement>();
            problem.GetProperty("code").GetString().Should().Be("invalid_formula");
            problem.GetProperty("diagnostics").Deserialize<FormulaDiagnostic[]>(JsonSerializerOptions.Web)
                .Should().Equal(diagnostic);
        }

        await AssertNoDerivedWorkAsync();
    }

    [Fact]
    public async Task ConcurrentCreatesLeaveOnePendingColumnAndOneReproduciblePublicationAcrossRestarts()
    {
        var a = await ImportAsync("Load", """
            2024-01-01T00:00:00Z,6
            2024-01-01T01:00:00Z,20
            2024-01-01T03:00:00Z,0
            """);
        var b = await ImportAsync("Solar", """
            2024-01-01T00:00:00Z,3
            2024-01-01T02:00:00Z,5
            2024-01-01T03:00:00Z,4
            """);
        string expression = $"{a.FormulaName} - {b.FormulaName} * 2";
        var preview = await PreviewAsync(expression);
        preview.Diagnostics.Should().BeEmpty();
        (preview.Unit, preview.Period, preview.Alignment).Should().Be(("kW", "Hour", "UTC"));
        preview.Inputs.Should().BeEquivalentTo(new[] { Version(a), Version(b) });
        preview.Points.Should().Equal(new FormulaPoint(Start, 0), new FormulaPoint(Start.AddHours(3), -8));

        Guid key = Guid.NewGuid();
        Receipt[] retries = await Task.WhenAll(CreateAsync("net", expression, key), CreateAsync("net", expression, key));
        var pending = retries[0];
        retries[1].Should().Be(pending);
        pending.Freshness.Should().Be("Recalculating");
        pending.CurrentVersionId.Should().BeNull();
        pending.DesiredFormulaRevisionId.Should().NotBeEmpty();
        using var conflict = await CreateRequestAsync("net", expression, Guid.NewGuid());
        conflict.StatusCode.Should().Be(HttpStatusCode.Conflict);
        using var reused = await CreateRequestAsync("other", expression, key);
        reused.StatusCode.Should().Be(HttpStatusCode.Conflict);

        await _fixture.RestartAsync();
        (await CreateAsync("net", expression, key)).Should().Be(pending);
        var item = await FindAsync("net");
        item.Id.Should().Be(pending.SeriesId);
        item.DesiredFormulaRevisionId.Should().Be(pending.DesiredFormulaRevisionId);
        item.Freshness.Should().Be("Recalculating");
        string windowUrl = await FollowAsync(item.Id);
        var before = (await Client.GetFromJsonAsync<SheetWindow>(windowUrl))!;
        before.Columns.Single().Freshness.Should().Be("Recalculating");
        before.Columns.Single().ResolvedVersionId.Should().BeNull();
        before.Rows.Should().BeEmpty();

        var runs = await Task.WhenAll(RunAsync(), RunAsync());
        runs.Should().BeEquivalentTo(new[] { true, false });
        await _fixture.RestartAsync();
        (await RunAsync()).Should().BeFalse();
        var status = (await Client.GetFromJsonAsync<Status>(pending.StatusUrl))!;
        status.Freshness.Should().Be("Current");
        Guid version = status.CurrentVersionId!.Value;
        var refreshed = (await Client.GetFromJsonAsync<SheetWindow>(windowUrl))!;
        var column = refreshed.Columns.Single();
        column.Selection.Should().Be("FollowCurrent");
        column.ResolvedVersionId.Should().Be(version);
        column.Freshness.Should().Be("Current");
        refreshed.Rows.Select(r => new FormulaPoint(r.At, r.Values[column.Id])).Should().Equal(preview.Points);

        var origin = await OriginAsync(item.Id, version);
        origin.SeriesId.Should().Be(item.Id);
        origin.VersionId.Should().Be(version);
        origin.Operation.Should().Be("Calculation");
        origin.FormulaRevisionId.Should().Be(pending.DesiredFormulaRevisionId);
        origin.Expression.Should().Be(expression);
        origin.LanguageVersion.Should().Be(1);
        origin.EvaluatorVersion.Should().Be(1);
        origin.MissingValuePolicy.Should().Be("Intersection");
        origin.Inputs.Should().BeEquivalentTo(preview.Inputs);
        origin.PointCount.Should().Be(2);
        origin.MinAt.Should().Be(Start);
        origin.MaxAt.Should().Be(Start.AddHours(3));
        origin.PayloadHash.Should().NotBeNullOrEmpty();
        using var wrongOwner = await Client.GetAsync($"/api/v1/series/{a.Id}/versions/{version}");
        wrongOwner.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // PostgreSQL xmin identifies the transaction that advanced each row.
        await using var check = Database.CreateCommand("""
            SELECT f.canonical_json, v.xmin = s.xmin AND a.xmin = v.xmin AND
                NOT EXISTS (SELECT FROM version_dependency d WHERE d.version_id = v.id AND d.xmin <> v.xmin)
            FROM time_series s
            JOIN formula_revision f ON f.series_id = s.id
            JOIN publication_attempt a ON a.series_id = s.id
            JOIN time_series_version v ON v.id = s.current_version_id
            WHERE s.id = $1
            """);
        check.Parameters.AddWithValue(item.Id);
        await using var reader = await check.ExecuteReaderAsync();
        (await reader.ReadAsync()).Should().BeTrue();
        reader.GetString(0).Should().Contain(a.Id.ToString()).And.Contain(b.Id.ToString());
        reader.GetBoolean(1).Should().BeTrue("the current pointer, attempt, version and lineage must commit together");
        (await reader.ReadAsync()).Should().BeFalse("replaying a create must not append a revision or a second attempt");
    }

    private sealed record VersionWindow(WindowColumn[] Columns, WindowRow[] Rows, string? NextCursor);

    [Fact]
    public async Task ScrollingKeepsExactDerivedOriginWhileRefreshAdvancesFollowingColumnsTogether()
    {
        var source = await ImportAsync("Load", "2024-01-01T00:00:00Z,1\n2024-01-01T01:00:00Z,2");
        string expression = $"{source.FormulaName} + 1";
        var derived = await CreateAsync("net", expression);
        string history = $"/api/v1/series/{derived.SeriesId}/versions";
        var empty = await Client.GetFromJsonAsync<JsonElement>(history);
        empty.GetProperty("items").GetArrayLength().Should().Be(0);
        (await RunAsync()).Should().BeTrue();
        Guid original = (await FindAsync("net")).CurrentVersionId!.Value;
        var origin = await OriginAsync(derived.SeriesId, original);
        var pin = new SheetColumn(Guid.NewGuid(), derived.SeriesId, "Pinned", original);
        var follow = new SheetColumn(Guid.NewGuid(), derived.SeriesId, "FollowCurrent");
        var input = new SheetColumn(Guid.NewGuid(), source.Id, "FollowCurrent");
        string url = await SaveSheetAsync(pin, follow, input);
        var first = (await Client.GetFromJsonAsync<VersionWindow>($"{url}?limit=1"))!;
        first.NextCursor.Should().NotBeNullOrEmpty();
        first.Columns.Select(c => c.ResolvedVersionId).Should().Equal(original, original, source.CurrentVersionId);

        Guid corrected = await SourceVersion.PublishAsync(Client, source.Id, source.CurrentVersionId!.Value,
            "Correction", "2024-01-01T01:00:00Z,20");
        var (_, tag) = await OpenAsync(derived.SeriesId);
        var changed = await EditAsync(derived.SeriesId, $"{source.FormulaName} + 2", tag);
        (await RunAsync()).Should().BeTrue();
        Guid latest = (await FindAsync("net")).CurrentVersionId!.Value;
        latest.Should().NotBe(original);

        var next = (await Client.GetFromJsonAsync<VersionWindow>($"{url}?cursor={first.NextCursor}"))!;
        next.Columns.Select(c => c.Selection).Should().Equal("Pinned", "FollowCurrent", "FollowCurrent");
        next.Columns.Select(c => c.ResolvedVersionId).Should().Equal(original, original, source.CurrentVersionId);
        next.Columns.Select(c => c.CurrentVersionId).Should().Equal(latest, latest, corrected);
        next.Rows.Single().Values.Should().BeEquivalentTo(
            new Dictionary<Guid, double> { [pin.Id] = 3, [follow.Id] = 3, [input.Id] = 2 });

        await _fixture.RestartAsync();
        var sheet = (await Client.GetFromJsonAsync<SheetDefinition>(url[..^"/window".Length]))!;
        sheet.Columns.Should().Equal(pin, follow, input);
        var fresh = (await Client.GetFromJsonAsync<VersionWindow>(url))!;
        fresh.Columns.Select(c => c.ResolvedVersionId).Should().Equal(original, latest, corrected);
        fresh.Columns.Select(c => c.UsingOlderVersion).Should().Equal(true, false, false);
        fresh.Rows.Last().Values.Should().BeEquivalentTo(
            new Dictionary<Guid, double> { [pin.Id] = 3, [follow.Id] = 22, [input.Id] = 20 });
        var historical = await OriginAsync(pin.SeriesId, pin.PinnedVersionId!.Value);
        historical.Should().BeEquivalentTo(origin);
        historical.FormulaRevisionId.Should().Be(derived.DesiredFormulaRevisionId);
        historical.Expression.Should().Be(expression);
        historical.EvaluatorVersion.Should().Be(1);
        var edge = historical.Inputs.Should().ContainSingle().Which;
        edge.Should().Be(Version(source));
        (await OriginAsync(edge.SeriesId, edge.VersionId)).Operation.Should().Be("Initial");
        var current = await OriginAsync(derived.SeriesId, latest);
        current.FormulaRevisionId.Should().Be(changed!.DesiredFormulaRevisionId);
        current.Inputs.Single().VersionId.Should().Be(corrected);
    }

    [Fact]
    public async Task ConditionalEditsRejectCyclesAndSkipEquivalentRevisions()
    {
        var source = await ImportAsync("Load");
        string expression = $"{source.FormulaName} + 1";
        var first = await CreateAsync("first", expression);
        (await RunAsync()).Should().BeTrue();
        var second = await CreateAsync("second", "first + first");
        (await RunAsync()).Should().BeTrue();
        var statuses = await Client.GetFromJsonAsync<Status[]>(
            $"/api/v1/series/statuses?ids={first.SeriesId},{second.SeriesId}");
        var firstVersion = statuses!.Single(s => s.SeriesId == first.SeriesId).CurrentVersionId!.Value;
        var secondVersion = statuses!.Single(s => s.SeriesId == second.SeriesId).CurrentVersionId!.Value;
        var origin = await OriginAsync(second.SeriesId, secondVersion);
        origin.Inputs.Should().Equal(new FormulaInputVersion(first.SeriesId, firstVersion, "first"));

        var (saved, tag) = await OpenAsync(first.SeriesId);
        saved.Should().Be(expression);
        await EditAsync(first.SeriesId, "first", tag, HttpStatusCode.UnprocessableEntity);
        await EditAsync(first.SeriesId, "second", tag, HttpStatusCode.UnprocessableEntity);
        await EditAsync(first.SeriesId, expression, null, HttpStatusCode.PreconditionRequired);
        var unchanged = await EditAsync(first.SeriesId, $" ( {expression} ) ", tag, HttpStatusCode.OK);
        unchanged!.Outcome.Should().Be("NoChange");
        unchanged.DesiredFormulaRevisionId.Should().Be(first.DesiredFormulaRevisionId);
        (await OpenAsync(first.SeriesId)).Should().Be((expression, tag));
        (await RunAsync()).Should().BeFalse();

        var changed = await EditAsync(first.SeriesId, $"{source.FormulaName} + 2", tag);
        changed!.DesiredFormulaRevisionId.Should().NotBe(first.DesiredFormulaRevisionId);
        changed.CurrentVersionId.Should().Be(firstVersion);
        await EditAsync(first.SeriesId, expression, tag, HttpStatusCode.PreconditionFailed);
        (await OpenAsync(first.SeriesId)).Tag.Should().NotBe(tag);
        (await OriginAsync(first.SeriesId, firstVersion)).Expression.Should().Be(expression);
    }

    [Fact]
    public async Task ConcurrentEditsCannotTogetherCreateACycle()
    {
        var source = await ImportAsync("Load");
        var left = await CreateAsync("left", source.FormulaName);
        var right = await CreateAsync("right", source.FormulaName);
        var (_, leftTag) = await OpenAsync(left.SeriesId);
        var (_, rightTag) = await OpenAsync(right.SeriesId);
        var edits = await Task.WhenAll(EditRequestAsync(left.SeriesId, "right", leftTag),
            EditRequestAsync(right.SeriesId, "left", rightTag));
        using var first = edits[0];
        using var second = edits[1];
        edits.Select(response => response.StatusCode).Should().BeEquivalentTo(
            new[] { HttpStatusCode.Accepted, HttpStatusCode.UnprocessableEntity });
        await using var count = Database.CreateCommand("SELECT count(*) FROM formula_revision");
        (await count.ExecuteScalarAsync()).Should().Be(3L);
    }

    [Fact]
    public async Task LateDivisionByZeroPreservesTheLastSuccessAndTheFailedDesiredDefinition()
    {
        string rows = string.Join('\n', Enumerable.Range(0, 5001).Select(i => $"{Start.AddHours(i):O},{5000 - i}"));
        var source = await ImportAsync("Load", rows);
        var initial = await CreateAsync("net", source.FormulaName);
        (await RunAsync()).Should().BeTrue();
        Guid version = (await FindAsync("net")).CurrentVersionId!.Value;
        string ratio = $"{source.FormulaName} / {source.FormulaName}";
        (await PreviewAsync(ratio, 0, 1, "kW")).Points.Should().Equal(new FormulaPoint(Start, 1));
        var diagnostic = (await PreviewAsync(ratio, 5000, 5001, "kW")).Diagnostics.Single();
        diagnostic.At.Should().Be(Start.AddHours(5000));

        var (_, tag) = await OpenAsync(initial.SeriesId);
        var changed = await EditAsync(initial.SeriesId, ratio, tag);
        (await RunAsync()).Should().BeTrue();
        await _fixture.RestartAsync();
        (await RunAsync()).Should().BeFalse();
        var failed = (await Client.GetFromJsonAsync<Status>(initial.StatusUrl))!;
        failed.Freshness.Should().Be("Failed");
        failed.Detail.Should().NotBeNullOrEmpty();
        failed.CurrentVersionId.Should().Be(version);
        failed.DesiredFormulaRevisionId.Should().Be(changed!.DesiredFormulaRevisionId);
        (await OpenAsync(initial.SeriesId)).Expression.Should().Be(ratio);
        (await OriginAsync(initial.SeriesId, version)).PointCount.Should().Be(5001);
        await using var attempt = Database.CreateCommand("""
            SELECT a.error_at FROM publication_attempt a
            LEFT JOIN point_payload p ON p.attempt_id = a.id
            WHERE a.formula_revision_id = $1 AND a.status = 'Failed' AND p.id IS NULL
            """);
        attempt.Parameters.AddWithValue(changed.DesiredFormulaRevisionId);
        (await attempt.ExecuteScalarAsync()).Should().Be(Start.AddHours(5000));
    }

    [Fact]
    public async Task EmptyIntersectionFailsWithoutCreatingAVersion()
    {
        var a = await ImportAsync("Load");
        var b = await ImportAsync("Solar", "2024-01-01T01:00:00Z,1");
        var pending = await CreateAsync("net", $"{a.FormulaName} - {b.FormulaName}");
        (await RunAsync()).Should().BeTrue();
        var failed = (await Client.GetFromJsonAsync<Status>(pending.StatusUrl))!;
        failed.Freshness.Should().Be("Failed");
        failed.CurrentVersionId.Should().BeNull();
        failed.Detail.Should().NotBeNullOrEmpty();
        await using var count = Database.CreateCommand("SELECT count(*) FROM time_series_version WHERE series_id = $1");
        count.Parameters.AddWithValue(pending.SeriesId);
        (await count.ExecuteScalarAsync()).Should().Be(0L);
    }

    [Fact]
    public async Task RevisionChangedDuringCopySupersedesPrivateWorkBeforePublication()
    {
        var a = await ImportAsync("Load");
        var first = await CreateAsync("net", a.FormulaName);
        var (_, tag) = await OpenAsync(first.SeriesId);
        await using var connection = await Database.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        // Let the worker claim a revision and read inputs but block its COPY.
        await using var gate = new NpgsqlCommand("LOCK TABLE time_series_point IN SHARE MODE", connection, transaction);
        await gate.ExecuteNonQueryAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        Task<bool> running = new CalculationRunner(Database).RunOnceAsync(timeout.Token);
        await WaitForPointLocksAsync("RowExclusiveLock", 1, timeout.Token);

        var latest = await EditAsync(first.SeriesId, $"{a.FormulaName} + 1", tag);
        await transaction.CommitAsync();
        (await running).Should().BeTrue();
        (await FindAsync("net")).CurrentVersionId.Should().BeNull();
        await using var attempt = Database.CreateCommand("""
            SELECT status FROM publication_attempt WHERE formula_revision_id = $1
            """);
        attempt.Parameters.AddWithValue(first.DesiredFormulaRevisionId);
        (await attempt.ExecuteScalarAsync()).Should().Be("Superseded");

        (await RunAsync()).Should().BeTrue();
        Guid version = (await FindAsync("net")).CurrentVersionId!.Value;
        (await OriginAsync(first.SeriesId, version)).FormulaRevisionId.Should().Be(latest!.DesiredFormulaRevisionId);
    }

    private Task<bool> RunAsync() => new CalculationRunner(Database).RunOnceAsync(CancellationToken.None);
    private static FormulaInputVersion Version(SeriesSummary series) =>
        new(series.Id, series.CurrentVersionId!.Value, series.FormulaName);

    private async Task<SeriesSummary> ImportAsync(string name, string rows = OnePoint, string period = "Hour", string unit = "kW")
    {
        await ImportCsv.PublishAsync(Client, name, rows, period, unit);
        return await FindAsync(name);
    }

    private async Task<SeriesSummary> FindAsync(string name) =>
        (await Client.GetFromJsonAsync<Library>($"/api/v1/series?search={name}"))!.Items.Single(i => i.DisplayName == name);

    private async Task<FormulaPreview> PreviewAsync(string expression, int from = 0, int to = 4, string? unit = null)
    {
        using var response = await Client.PostAsJsonAsync("/api/v1/formula-previews",
            new { expression, unit, from = Start.AddHours(from), to = Start.AddHours(to) });
        response.StatusCode.Should().Be(HttpStatusCode.OK, "the server returned {0}", await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<FormulaPreview>())!;
    }

    private async Task<HttpResponseMessage> CreateRequestAsync(string name, string expression, Guid key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/series/derived")
        {
            Content = JsonContent.Create(new { displayName = name, formulaName = name, expression })
        };
        request.Headers.Add("Idempotency-Key", key.ToString());
        return await Client.SendAsync(request);
    }

    private async Task<Receipt> CreateAsync(string name, string expression, Guid? key = null)
    {
        using var response = await CreateRequestAsync(name, expression, key ?? Guid.NewGuid());
        response.StatusCode.Should().Be(HttpStatusCode.Accepted, "the server returned {0}", await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<Receipt>())!;
    }

    private async Task<(string Expression, string Tag)> OpenAsync(Guid series)
    {
        using var response = await Client.GetAsync($"/api/v1/series/{series}/definition");
        response.EnsureSuccessStatusCode();
        response.Headers.ETag!.IsWeak.Should().BeFalse();
        var definition = await response.Content.ReadFromJsonAsync<JsonElement>();
        return (definition.GetProperty("expression").GetString()!, response.Headers.ETag.Tag);
    }

    private async Task<HttpResponseMessage> EditRequestAsync(Guid series, string expression, string? tag)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/series/{series}/definition")
        {
            Content = JsonContent.Create(new { expression, unit = "kW" })
        };
        if (tag is not null)
            request.Headers.Add("If-Match", tag);
        return await Client.SendAsync(request);
    }

    private async Task<Receipt?> EditAsync(Guid series, string expression, string? tag,
        HttpStatusCode expected = HttpStatusCode.Accepted)
    {
        using var response = await EditRequestAsync(series, expression, tag);
        response.StatusCode.Should().Be(expected, "the server returned {0}", await response.Content.ReadAsStringAsync());
        return response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<Receipt>() : null;
    }

    private async Task<VersionOrigin> OriginAsync(Guid series, Guid version) =>
        (await Client.GetFromJsonAsync<VersionOrigin>($"/api/v1/series/{series}/versions/{version}"))!;

    private Task<string> FollowAsync(Guid series) =>
        SaveSheetAsync(new SheetColumn(Guid.NewGuid(), series, "FollowCurrent"));

    private async Task<string> SaveSheetAsync(params SheetColumn[] columns)
    {
        var sheet = (await Client.GetFromJsonAsync<SheetSummary[]>("/api/v1/sheets"))!.Single();
        string url = $"/api/v1/sheets/{sheet.Id}";
        using var current = await Client.GetAsync(url);
        using var request = new HttpRequestMessage(HttpMethod.Put, url)
        {
            Content = JsonContent.Create(new SheetDefinition(sheet.Id, sheet.Title, columns))
        };
        request.Headers.IfMatch.Add(current.Headers.ETag!);
        using var saved = await Client.SendAsync(request);
        saved.EnsureSuccessStatusCode();
        return $"{url}/window";
    }

    private async Task AssertNoDerivedWorkAsync()
    {
        await using var query = Database.CreateCommand("""
            SELECT EXISTS (SELECT FROM time_series WHERE kind = 'Derived')
                OR EXISTS (SELECT FROM formula_revision)
                OR EXISTS (SELECT FROM publication_attempt WHERE formula_revision_id IS NOT NULL)
                OR EXISTS (SELECT FROM time_series_version WHERE operation = 'Calculation')
            """);
        (await query.ExecuteScalarAsync()).Should().Be(false);
    }
}
