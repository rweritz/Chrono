using Chrono.TimeSeries.Formulas;
using System.Net;
using System.Net.Http.Json;
using Chrono.Workbench.Persistence;
using FluentAssertions;
using Xunit;

namespace Chrono.Workbench.Test;

public sealed partial class FormulaApiTest
{
    [Fact]
    public async Task ChangingOnlyPolicyRevisesTheDefinitionAndFailedThrowPreservesUnionValues()
    {
        var a = await ImportAsync("Load", "2024-01-01T00:00:00Z,1\n2024-01-01T01:00:00Z,0");
        var b = await ImportAsync("Solar", "2024-01-01T01:00:00Z,2\n2024-01-01T02:00:00Z,3");
        string expression = $"{a.FormulaName} - {b.FormulaName}";
        var target = await CreateAsync("net", expression);
        (await RunAsync()).Should().BeTrue();
        string url = $"/api/v1/series/{target.SeriesId}/definition";

        async Task<Receipt> Change(string policy, HttpStatusCode expected = HttpStatusCode.Accepted)
        {
            using var request = new HttpRequestMessage(HttpMethod.Put, url)
            {
                Content = JsonContent.Create(new { expression, missingValuePolicy = policy })
            };
            request.Headers.Add("If-Match", (await OpenAsync(target.SeriesId)).Tag);
            using var result = await Client.SendAsync(request);
            result.StatusCode.Should().Be(expected);
            (await Client.GetFromJsonAsync<FormulaDefinition>(url))!.MissingValuePolicy.Should().Be(policy);
            return (await result.Content.ReadFromJsonAsync<Receipt>())!;
        }

        async Task<FormulaPreview> Preview(string missingValuePolicy)
        {
            using var result = await Client.PostAsJsonAsync("/api/v1/formula-previews",
                new { expression, missingValuePolicy, from = Start, to = Start.AddHours(3) });
            return (await result.Content.ReadFromJsonAsync<FormulaPreview>())!;
        }

        var union = await Preview("UnionWithZero");
        union.Points.Select(p => p.Value).Should().Equal(1, -2, -3);
        var changed = await Change("UnionWithZero");
        changed.DesiredFormulaRevisionId.Should().NotBe(target.DesiredFormulaRevisionId);
        (await RunAsync()).Should().BeTrue();
        var same = await Change("UnionWithZero", HttpStatusCode.OK);
        same.Outcome.Should().Be("NoChange");
        var version = same.CurrentVersionId!.Value;
        (await OriginAsync(target.SeriesId, version)).MissingValuePolicy.Should().Be("UnionWithZero");
        (await RunAsync()).Should().BeFalse();

        (await Preview("Throw")).Diagnostics.Single().At.Should().Be(Start);
        var failed = await Change("Throw");
        (await RunAsync()).Should().BeTrue();
        var status = (await Client.GetFromJsonAsync<Status>(target.StatusUrl))!;
        status.Freshness.Should().Be("Failed");
        status.DesiredFormulaRevisionId.Should().Be(failed.DesiredFormulaRevisionId);
        status.CurrentVersionId.Should().Be(version);
        var saved = (await Client.GetFromJsonAsync<VersionWindow>($"/api/v1/series/{target.SeriesId}/window"))!;
        saved.Rows.Select(r => new FormulaPoint(r.At, r.Values.Single().Value)).Should().Equal(union.Points);
        saved.Columns.Single().UsingOlderVersion.Should().BeTrue();
    }

    [Fact]
    public async Task StaticPreviewNeedsNoWindowAndInputBudgetCountsAllValuesAtEachTimestamp()
    {
        var a = await ImportAsync("Load");
        var b = await ImportAsync("Solar");
        string expression = $"sum({a.FormulaName} - {b.FormulaName},1d)";
        using var result = await Client.PostAsJsonAsync("/api/v1/formula-previews", new { expression });
        result.StatusCode.Should().Be(HttpStatusCode.OK);
        var preview = (await result.Content.ReadFromJsonAsync<FormulaPreview>())!;
        preview.Diagnostics.Should().BeEmpty();
        preview.Points.Should().BeEmpty();
        preview.Inputs.Should().BeEmpty();
        preview.Period.Should().Be("Day");
        using var partial = await Client.PostAsJsonAsync("/api/v1/formula-previews", new { expression, from = Start });
        partial.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var versions = new[] { a, b }.ToDictionary(s => s.Id, s => s.CurrentVersionId!.Value);
        await using var batches = new FormulaData(Database, versions, inputLimit: 1)
            .ReadAsync(versions.Keys.ToArray(), null, null, default)
            .GetAsyncEnumerator();
        var error = await Assert.ThrowsAsync<FormulaException>(() => batches.MoveNextAsync().AsTask());
        error.Message.Should().Contain("smaller window");
        await AssertNoDerivedWorkAsync();
    }

    [Theory]
    [InlineData("sum", 6, 14)]
    [InlineData("average", 3, 7)]
    [InlineData("count", 2, 2)]
    [InlineData("min", 2, 4)]
    [InlineData("max", 4, 10)]
    public async Task PreviewPublicationAndDisplayAgreeAcrossSparseCalendarPages(string function, int feb, int april)
    {
        var source = await ImportAsync("Meter", """
            2024-01-31T12:00:00Z,50
            2024-02-01T01:00:00Z,2
            2024-02-29T23:00:00Z,4
            2024-04-04T00:00:00Z,4
            2024-04-30T23:00:00Z,10
            2024-05-01T00:00:00Z,100
            """);
        string url = await FollowAsync(source.Id);
        string bounds = "from=2024-01-15T00:00:00Z&to=2024-04-02T00:00:00Z";
        string view = $"{url}?{bounds}&rollup={function}&period=1mo&limit=1";
        string expression = $"{function}({source.FormulaName},1mo)";
        var preview = await PreviewAsync(expression, 14 * 24, 92 * 24);
        preview.Diagnostics.Should().BeEmpty();
        preview.Points.Should().Equal(new FormulaPoint(Start.AddMonths(1), feb), new FormulaPoint(Start.AddMonths(3), april));
        preview.Unit.Should().Be(function == "count" ? "count" : "kW");

        var first = (await Client.GetFromJsonAsync<VersionWindow>(view))!;
        first.NextCursor.Should().NotBeNullOrEmpty();
        var second = (await Client.GetFromJsonAsync<VersionWindow>($"{view}&cursor={first.NextCursor}"))!;
        second.NextCursor.Should().BeNull();
        var column = first.Columns.Single();
        (column.Period, column.Unit, column.ResolvedVersionId).Should().Be(("Month", preview.Unit!, source.CurrentVersionId));
        first.Rows.Concat(second.Rows).Select(r => new FormulaPoint(r.At, r.Values[column.Id])).Should().Equal(preview.Points);
        await AssertNoDerivedWorkAsync();

        var target = await CreateAsync("monthly", expression);
        (await RunAsync()).Should().BeTrue();
        var saved = (await Client.GetFromJsonAsync<VersionWindow>($"/api/v1/series/{target.SeriesId}/window?{bounds}"))!;
        saved.Rows.Select(r => new FormulaPoint(r.At, r.Values.Single().Value)).Should().Equal(preview.Points);
        var origin = await OriginAsync(target.SeriesId, saved.Columns.Single().ResolvedVersionId!.Value);
        origin.PointCount.Should().Be(4);
        origin.Inputs.Should().Equal(Version(source));
    }

    [Fact]
    public async Task NestedMixedPeriodsCarryPartialBucketsAcrossDatabasePages()
    {
        // Input page 2 starts partway through January 15, after 4,096 five-minute samples.
        string values = string.Join('\n', Enumerable.Range(0, 5000).Select(i => $"{Start.AddMinutes(i * 5):O},1"));
        var source = await ImportAsync("Meter", values, "FiveMinutes");
        var daily = await ImportAsync("Daily", "2024-01-01T00:00:00Z,5\n2024-01-15T00:00:00Z,10", "Day");
        string expression = $"sum(sum({source.FormulaName},1d) + {daily.FormulaName},1mo)";
        var preview = await PreviewAsync(expression, 0, 1);
        preview.Diagnostics.Should().BeEmpty();
        preview.Points.Should().Equal(new FormulaPoint(Start, 288 * 2 + 15));
        var target = await CreateAsync("monthly", expression);
        (await RunAsync()).Should().BeTrue();
        var saved = (await Client.GetFromJsonAsync<VersionWindow>($"/api/v1/series/{target.SeriesId}/window"))!;
        saved.Rows.Single().Values.Single().Value.Should().Be(preview.Points.Single().Value);

        string url = await FollowAsync(source.Id);
        var view = (await Client.GetFromJsonAsync<VersionWindow>(
            $"{url}?to=2024-01-01T01:00:00Z&rollup=count&period=1mo"))!;
        view.Rows.Single().Values.Single().Value.Should().Be(5000);
    }

    [Fact]
    public async Task DisplayRequiresCompatibleColumnsAndCursorsKeepTheirOriginalTransformAndVersions()
    {
        var source = await ImportAsync("Meter", "2024-01-01T00:00:00Z,2\n2024-01-02T00:00:00Z,3");
        var weekly = await ImportAsync("Weekly", period: "Week");
        string url = await SaveSheetAsync(new SheetColumn(Guid.NewGuid(), source.Id, "FollowCurrent"),
            new SheetColumn(Guid.NewGuid(), weekly.Id, "FollowCurrent"));
        foreach (var filter in new[] { "rollup=sum&period=1mo", "rollup=sum", "period=1y", "rollup=avg&period=1w" })
        {
            using var response = await Client.GetAsync($"{url}?{filter}");
            response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        }

        url = await FollowAsync(source.Id);
        string view = $"{url}?rollup=sum&period=1d&limit=1";
        var first = (await Client.GetFromJsonAsync<VersionWindow>(view))!;
        first.NextCursor.Should().NotBeNullOrEmpty();
        foreach (var filter in new[] { "", "rollup=sum&period=1mo&", "rollup=count&period=1d&" })
        {
            using var response = await Client.GetAsync($"{url}?{filter}cursor={first.NextCursor}");
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        Guid corrected = await SourceVersion.PublishAsync(Client, source.Id, source.CurrentVersionId!.Value,
            "Correction", "2024-01-02T00:00:00Z,7");
        var second = (await Client.GetFromJsonAsync<VersionWindow>($"{view}&cursor={first.NextCursor}"))!;
        second.Rows.Single().Values.Single().Value.Should().Be(3);
        second.Columns.Single().ResolvedVersionId.Should().Be(source.CurrentVersionId);
        second.Columns.Single().CurrentVersionId.Should().Be(corrected);
        var fresh = (await Client.GetFromJsonAsync<VersionWindow>($"{url}?rollup=sum&period=1d"))!;
        fresh.Rows.Last().Values.Single().Value.Should().Be(7);
        await AssertNoDerivedWorkAsync();
    }
}
