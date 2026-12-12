using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Chrono.Workbench.Persistence;
using FluentAssertions;
using Xunit;

namespace Chrono.Workbench.Test;

[Collection("Workbench")]
public sealed class SheetTest(WorkbenchFixture fixture)
{
    private HttpClient Client => fixture.Client;
    private readonly string _name = $"South {Guid.NewGuid():N}";

    private sealed record Page(WindowColumn[] Columns, WindowRow[] Rows, string? NextCursor);
    private sealed record LibraryPage(SeriesSummary[] Items, string? NextCursor);
    private sealed record Versions(VersionSummary[] Items, string? NextCursor);

    [Fact]
    public async Task LibraryPagesSearchCurrentPublishedIdentitiesAndRespectArchiveFilter()
    {
        const string point = "2024-01-01T00:00:00Z,1";
        var second = await ImportCsv.PublishAsync(Client, _name + " B", point);
        var first = await ImportCsv.PublishAsync(Client, _name + " A", point);

        string url = $"/api/v1/series?search={Uri.EscapeDataString(_name.ToLowerInvariant())}&limit=1";
        LibraryPage page = (await Client.GetFromJsonAsync<LibraryPage>(url))!;
        SeriesSummary item = page.Items.Should().ContainSingle().Which;
        item.Id.Should().Be(first.SeriesId);
        item.CurrentVersionId.Should().Be(first.VersionId);
        item.Kind.Should().Be("Source");
        page.NextCursor.Should().NotBeNullOrEmpty();

        LibraryPage next = (await Client.GetFromJsonAsync<LibraryPage>($"{url}&cursor={page.NextCursor}"))!;
        next.Items.Should().ContainSingle().Which.Id.Should().Be(second.SeriesId);
        next.NextCursor.Should().BeNull();
        await AssertProblemAsync($"/api/v1/series?search=other&cursor={page.NextCursor}", "invalid_cursor");

        await using var archive = fixture.Database.CreateCommand("UPDATE time_series SET archived = true WHERE id = $1");
        archive.Parameters.AddWithValue(first.SeriesId);
        await archive.ExecuteNonQueryAsync();

        string byFormula = $"/api/v1/series?search={item.FormulaName}";
        (await Client.GetFromJsonAsync<LibraryPage>(byFormula))!.Items.Should().BeEmpty();
        LibraryPage archived = (await Client.GetFromJsonAsync<LibraryPage>(byFormula + "&includeArchived=true"))!;
        archived.Items.Should().ContainSingle().Which.Archived.Should().BeTrue();
    }

    [Fact]
    public async Task SavesColumnOrderUnderStrongETagAndRollsBackInvalidReplacements()
    {
        var series = await ImportCsv.PublishAsync(Client, _name, "2024-01-01T00:00:00Z,1");
        var (sheet, tag) = await OpenAsync();
        SheetColumn first = Column(series.SeriesId);
        SheetColumn second = Column(series.SeriesId);
        var edited = sheet with { Title = "Two views", Columns = [second, first] };
        using HttpResponseMessage saved = await PutAsync(edited, tag);
        saved.EnsureSuccessStatusCode();
        saved.Headers.ETag!.IsWeak.Should().BeFalse();
        saved.Headers.ETag.Tag.Should().NotBe(tag);

        using HttpResponseMessage stale = await PutAsync(sheet, tag);
        stale.StatusCode.Should().Be(HttpStatusCode.PreconditionFailed);
        using HttpResponseMessage missing = await PutAsync(sheet, null);
        missing.StatusCode.Should().Be(HttpStatusCode.PreconditionRequired);
        using HttpResponseMessage invalid = await PutAsync(
            edited with { Title = "Invalid", Columns = [Column(Guid.NewGuid())] }, saved.Headers.ETag.Tag);
        invalid.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        var (reopened, newTag) = await OpenAsync();
        reopened.Should().BeEquivalentTo(edited, options => options.WithStrictOrdering());
        newTag.Should().Be(saved.Headers.ETag.Tag);
    }

    [Fact]
    public async Task VersionPagesAndSingleSeriesWindowsKeepTheirPlaceAcrossRestore()
    {
        var (id, initial) = await ImportCsv.PublishAsync(Client, _name,
            "2024-01-01T00:00:00Z,1\n2024-01-01T01:00:00Z,2");
        Guid correction = await SourceVersion.PublishAsync(Client, id, initial, "Correction",
            "2024-01-01T01:00:00Z,0");

        string series = $"/api/v1/series/{id}";
        string history = $"{series}/versions";
        Versions first = (await Client.GetFromJsonAsync<Versions>($"{history}?limit=1"))!;
        var start = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        first.Items.Should().Equal(new VersionSummary(correction, 2, "Correction", 2, start, start.AddHours(1)));
        first.NextCursor.Should().NotBeNullOrEmpty();

        string window = $"{series}/window";
        Page current = (await Client.GetFromJsonAsync<Page>($"{window}?version=current&limit=1"))!;
        current.Columns.Single().Selection.Should().Be("FollowCurrent");
        current.Rows.Single().Values[id].Should().Be(1);
        current.NextCursor.Should().NotBeNullOrEmpty();

        Guid restored = await SourceVersion.PublishAsync(Client, id, correction, "Restore", restoredFromVersionId: initial);
        Versions last = (await Client.GetFromJsonAsync<Versions>($"{history}?cursor={first.NextCursor}"))!;
        last.Items.Should().Equal(new VersionSummary(initial, 1, "Initial", 2, start, start.AddHours(1)));
        last.NextCursor.Should().BeNull();
        Versions refreshed = (await Client.GetFromJsonAsync<Versions>(history))!;
        refreshed.Items.Select(i => i.VersionId).Should().Equal(restored, correction, initial);
        var origin = (await Client.GetFromJsonAsync<VersionOrigin>($"{history}/{restored}"))!;
        origin.Operation.Should().Be("Restore");
        origin.PredecessorId.Should().Be(correction);
        origin.RestoredFromVersionId.Should().Be(initial);
        origin.DisplayName.Should().Be(_name);
        var identity = (await Client.GetFromJsonAsync<SeriesSummary>(series))!;
        identity.CurrentVersionId.Should().Be(restored);
        identity.FormulaName.Should().Be(origin.FormulaName);

        Page more = (await Client.GetFromJsonAsync<Page>($"{window}?cursor={current.NextCursor}"))!;
        more.Columns.Single().ResolvedVersionId.Should().Be(correction);
        more.Columns.Single().CurrentVersionId.Should().Be(restored);
        more.Rows.Single().Values[id].Should().Be(0);
        Page latest = (await Client.GetFromJsonAsync<Page>(window))!;
        latest.Rows.Last().Values[id].Should().Be(2);

        Page pinned = (await Client.GetFromJsonAsync<Page>(
            $"{window}?version={correction}&from=2024-01-01T01:00:00Z&to=2024-01-01T02:00:00Z"))!;
        pinned.Columns.Single().Selection.Should().Be("Pinned");
        pinned.Columns.Single().PinnedVersionId.Should().Be(correction);
        pinned.Rows.Single().Values[id].Should().Be(0);

        await AssertProblemAsync($"{window}?version={correction}&cursor={current.NextCursor}", "invalid_cursor");
        await AssertProblemAsync($"{window}?version=bad", "invalid_version");
        await AssertProblemAsync($"{history}?limit=0", "invalid_limit");
        await AssertProblemAsync($"/api/v1/series/{Guid.NewGuid()}/versions?cursor={first.NextCursor}", "invalid_cursor");
    }

    [Fact]
    public async Task ForeignAndInconsistentPinsAreRejectedWithoutChangingTheSavedLayout()
    {
        const string point = "2024-01-01T00:00:00Z,1";
        var a = await ImportCsv.PublishAsync(Client, _name + " A", point);
        var b = await ImportCsv.PublishAsync(Client, _name + " B", point);
        var pin = new SheetColumn(Guid.NewGuid(), a.SeriesId, "Pinned", a.VersionId);
        await SaveAsync(pin);
        var (sheet, tag) = await OpenAsync();
        foreach (var invalid in new[]
        {
            pin with { PinnedVersionId = b.VersionId },
            pin with { PinnedVersionId = null },
            pin with { Selection = "FollowCurrent" },
            pin with { Selection = "Invalid" }
        })
        {
            using var rejected = await PutAsync(sheet with { Columns = [invalid] }, tag);
            rejected.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        }

        var (saved, sameTag) = await OpenAsync();
        sameTag.Should().Be(tag);
        saved.Columns.Should().Equal(pin);
        foreach (string path in new[] { $"window?version={b.VersionId}", $"versions/{b.VersionId}" })
        {
            using var wrong = await Client.GetAsync($"/api/v1/series/{a.SeriesId}/{path}");
            wrong.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        using var missing = await Client.GetAsync($"/api/v1/series/{Guid.NewGuid()}/versions");
        missing.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task SparseWindowKeepsOriginalColumnsAndVersionsAcrossPublicationAndLayoutChange()
    {
        var a = await ImportCsv.PublishAsync(Client, _name + " A", """
            2024-01-01T00:00:00Z,999
            2024-01-01T00:00:00.123456Z,0
            2024-01-01T00:00:00.123458Z,3
            2024-01-01T03:00:00Z,999
            """, "NonStandard");
        var b = await ImportCsv.PublishAsync(Client, _name + " B", """
            2024-01-01T00:00:00.123457Z,2
            2024-01-01T00:00:00.123458Z,4
            2024-01-01T02:00:00Z,5
            """, "NonStandard");
        SheetColumn left = Column(a.SeriesId);
        SheetColumn right = Column(b.SeriesId);
        string url = await SaveAsync(left, right);
        const string bounds = "?from=2024-01-01T01:00:00.123456%2B01:00&to=2024-01-01T03:00:00Z&limit=2";

        Page first = (await Client.GetFromJsonAsync<Page>(url + bounds))!;
        first.Columns.Select(c => c.Id).Should().Equal(left.Id, right.Id);
        first.Columns.Select(c => c.ResolvedVersionId).Should().Equal(a.VersionId, b.VersionId);
        first.NextCursor.Should().NotBeNullOrEmpty();
        first.Rows[0].Values.Should().Equal(new Dictionary<Guid, double> { [left.Id] = 0 });
        first.Rows[1].Values.Should().Equal(new Dictionary<Guid, double> { [right.Id] = 2 });

        Guid replacement = await SourceVersion.PublishAsync(Client, a.SeriesId, a.VersionId, "Replacement",
            "2024-01-01T01:00:00Z,42");
        await SaveAsync(left);
        Page next = (await Client.GetFromJsonAsync<Page>($"{url}{bounds}&cursor={first.NextCursor}"))!;
        next.NextCursor.Should().BeNull();
        next.Columns.Select(c => c.Id).Should().Equal(left.Id, right.Id);
        next.Columns[0].ResolvedVersionId.Should().Be(a.VersionId);
        next.Columns[0].CurrentVersionId.Should().Be(replacement);
        next.Columns[0].UsingOlderVersion.Should().BeTrue();
        next.Rows[0].Values.Should().BeEquivalentTo(new Dictionary<Guid, double> { [left.Id] = 3, [right.Id] = 4 });
        next.Rows[1].Values.Should().Equal(new Dictionary<Guid, double> { [right.Id] = 5 });

        var midnight = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        first.Rows.Concat(next.Rows).Select(r => r.At).Should().Equal(
            midnight.AddMicroseconds(123456), midnight.AddMicroseconds(123457),
            midnight.AddMicroseconds(123458), midnight.AddHours(2));
        Page refreshed = (await Client.GetFromJsonAsync<Page>(url + bounds))!;
        refreshed.Columns.Should().ContainSingle().Which.ResolvedVersionId.Should().Be(replacement);
        refreshed.Rows.Should().ContainSingle().Which.Values[left.Id].Should().Be(42);
        await AssertProblemAsync($"{url}?cursor={first.NextCursor}", "invalid_cursor");
    }

    [Fact]
    public async Task MissingVersionRemainsAbsentEvenIfFirstPublicationArrivesBetweenPages()
    {
        var source = await ImportCsv.PublishAsync(Client, _name, "2024-01-01T00:00:00Z,1\n2024-01-01T01:00:00Z,2");
        SheetColumn pending = Column(Guid.NewGuid());
        await using var create = fixture.Database.CreateCommand("""
            INSERT INTO time_series (id, display_name, formula_name, unit, period, alignment)
                VALUES ($1, $2, $3, 'kW', 'Hour', 'UTC')
            """);
        create.Parameters.AddWithValue(pending.SeriesId);
        create.Parameters.AddWithValue(_name + " pending");
        create.Parameters.AddWithValue($"pending_{pending.SeriesId:N}");
        await create.ExecuteNonQueryAsync();

        string url = await SaveAsync(pending, Column(source.SeriesId));
        Page first = (await Client.GetFromJsonAsync<Page>(url + "?limit=1"))!;
        first.Columns[0].ResolvedVersionId.Should().BeNull();
        first.Columns[0].Availability.Should().Be("Unavailable");
        Guid version = await PublishPendingAsync(pending.SeriesId);
        Page last = (await Client.GetFromJsonAsync<Page>($"{url}?cursor={first.NextCursor}"))!;
        last.Columns[0].ResolvedVersionId.Should().BeNull();
        last.Columns[0].CurrentVersionId.Should().Be(version);
        last.Rows.Should().ContainSingle().Which.Values.Should().NotContainKey(pending.Id);
        Page refreshed = (await Client.GetFromJsonAsync<Page>(url))!;
        refreshed.Rows[1].Values[pending.Id].Should().Be(42);
    }

    [Fact]
    public async Task LimitsUnionPagesToTwoHundredByDefaultAndFiveHundredAtMost()
    {
        var start = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        string rows = string.Join('\n', Enumerable.Range(0, 701).Select(i => $"{start.AddHours(i):O},{i}"));
        var series = await ImportCsv.PublishAsync(Client, _name, rows);
        string url = await SaveAsync(Column(series.SeriesId));

        Page first = (await Client.GetFromJsonAsync<Page>(url))!;
        first.Rows.Should().HaveCount(200);
        Page second = (await Client.GetFromJsonAsync<Page>($"{url}?limit=999&cursor={first.NextCursor}"))!;
        second.Rows.Should().HaveCount(500);
        Page last = (await Client.GetFromJsonAsync<Page>($"{url}?cursor={second.NextCursor}"))!;
        last.NextCursor.Should().BeNull();
        first.Rows.Concat(second.Rows).Concat(last.Rows).Select(r => r.At)
            .Should().Equal(Enumerable.Range(0, 701).Select(i => start.AddHours(i)));
    }

    [Fact]
    public async Task CursorFitsRequestLineWithOneHundredColumns()
    {
        var series = await ImportCsv.PublishAsync(Client, _name, "2024-01-01T00:00:00Z,1\n2024-01-01T01:00:00Z,2");
        string url = await SaveAsync(Enumerable.Range(0, 100)
            .Select(_ => new SheetColumn(Guid.NewGuid(), series.SeriesId, "Pinned", series.VersionId)).ToArray());
        Page first = (await Client.GetFromJsonAsync<Page>(url + "?limit=1"))!;
        string nextUrl = $"{url}?cursor={first.NextCursor}";
        nextUrl.Length.Should().BeLessThan(8000);
        Page last = (await Client.GetFromJsonAsync<Page>(nextUrl))!;
        last.Rows.Should().ContainSingle().Which.Values.Should().HaveCount(100);
        last.Columns.Should().OnlyContain(c => c.Selection == "Pinned" && c.PinnedVersionId == series.VersionId);
        last.NextCursor.Should().BeNull();
    }

    [Fact]
    public async Task EmptySheetAndInvalidWindowParametersAreDistinct()
    {
        string url = await SaveAsync();
        Page page = (await Client.GetFromJsonAsync<Page>(url))!;
        page.Rows.Should().BeEmpty();
        page.Columns.Should().BeEmpty();
        page.NextCursor.Should().BeNull();
        await AssertProblemAsync(url + "?from=2024-01-01T00:00:00.1234567Z", "invalid_window");
        await AssertProblemAsync(url + "?to=2024-01-01T00:00:00", "invalid_window");
        await AssertProblemAsync(url + "?from=2025-01-01T00:00Z&to=2024-01-01T00:00Z", "invalid_window");
        await AssertProblemAsync(url + "?limit=0", "invalid_limit");
        await AssertProblemAsync(url + "?limit=two", "invalid_limit");
        await AssertProblemAsync(url + "?cursor=bogus", "invalid_cursor");
    }

    private static SheetColumn Column(Guid series) => new(Guid.NewGuid(), series, "FollowCurrent");

    private async Task<(SheetDefinition Sheet, string Tag)> OpenAsync()
    {
        var sheets = await Client.GetFromJsonAsync<SheetSummary[]>("/api/v1/sheets");
        using var response = await Client.GetAsync($"/api/v1/sheets/{sheets!.Single().Id}");
        response.EnsureSuccessStatusCode();
        return ((await response.Content.ReadFromJsonAsync<SheetDefinition>())!, response.Headers.ETag!.Tag);
    }

    private async Task<HttpResponseMessage> PutAsync(SheetDefinition sheet, string? tag)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/sheets/{sheet.Id}")
        {
            Content = JsonContent.Create(sheet)
        };
        if (tag is not null)
        {
            request.Headers.Add("If-Match", tag);
        }

        return await Client.SendAsync(request);
    }

    private async Task<string> SaveAsync(params SheetColumn[] columns)
    {
        var (sheet, tag) = await OpenAsync();
        using HttpResponseMessage saved = await PutAsync(sheet with { Columns = columns }, tag);
        saved.EnsureSuccessStatusCode();
        return $"/api/v1/sheets/{sheet.Id}/window";
    }

    private async Task AssertProblemAsync(string url, string code)
    {
        using HttpResponseMessage response = await Client.GetAsync(url);
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        problem.GetProperty("code").GetString().Should().Be(code);
    }

    // Simulate first publication for a previously unavailable identity.
    private async Task<Guid> PublishPendingAsync(Guid series)
    {
        Guid version = Guid.NewGuid();
        await using var publish = fixture.Database.CreateCommand("""
            INSERT INTO publication_attempt (id, idempotency_key, status, series_id)
                VALUES (@attempt, gen_random_uuid(), 'Succeeded', @series);
            INSERT INTO point_payload VALUES (@payload, @attempt);
            INSERT INTO time_series_point VALUES (@payload, '2024-01-01T01:00Z', 42);
            INSERT INTO time_series_version
                (id, series_id, attempt_id, point_payload_id, point_count, min_at, max_at, payload_hash)
                VALUES (@version, @series, @attempt, @payload, 1, '2024-01-01T01:00Z', '2024-01-01T01:00Z', 'hash');
            UPDATE time_series SET current_version_id = @version WHERE id = @series
            """);
        publish.Parameters.AddWithValue("series", series);
        publish.Parameters.AddWithValue("version", version);
        publish.Parameters.AddWithValue("payload", Guid.NewGuid());
        publish.Parameters.AddWithValue("attempt", Guid.NewGuid());
        await publish.ExecuteNonQueryAsync();
        return version;
    }
}
