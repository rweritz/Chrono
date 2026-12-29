using System.Net;
using System.Net.Http.Json;
using Chrono.Workbench.Persistence;
using FluentAssertions;
using Xunit;

namespace Chrono.Workbench.Test;

public sealed partial class FormulaApiTest
{
    [Fact]
    public async Task FormulaNamesComeFromTheDisplayNameAndStayUniqueAcrossSeriesKinds()
    {
        var source = await ImportAsync("Hallo1 Test");
        source.FormulaName.Should().Be("hallo1_test");
        await CreateAsync("Hallo1 Test!", "hallo1_test + 1");
        (await FindAsync("Hallo1 Test!")).FormulaName.Should().Be("hallo1_test_a");
        (await ImportAsync("HALLO1 Test")).FormulaName.Should().Be("hallo1_test_b");
        (await ImportAsync("123")).FormulaName.Should().Be("series_123");
        (await ImportAsync("123 Test-A  B")).FormulaName.Should().Be("series_123_testa__b");
        (await ImportAsync("!!!")).FormulaName.Should().Be("series");
    }

    [Fact]
    public async Task RenamingAndArchivingPreserveFormulaBindingsHistoryAndReservedNames()
    {
        var source = await ImportAsync("Load");
        Guid key = Guid.NewGuid();
        var pending = await CreateAsync("peak", source.FormulaName, key);
        string url = $"/api/v1/series/{pending.SeriesId}";
        using var collision = await Client.PutAsJsonAsync($"{url}/display-name", new { displayName = " Load " });
        collision.StatusCode.Should().Be(HttpStatusCode.Conflict);
        using var invalid = await Client.PutAsJsonAsync($"{url}/display-name", new { displayName = " " });
        invalid.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        using var rename = await Client.PutAsJsonAsync($"{url}/display-name", new { displayName = " Peak load " });
        rename.EnsureSuccessStatusCode();
        var renamed = (await rename.Content.ReadFromJsonAsync<SeriesSummary>())!;
        renamed.DisplayName.Should().Be("Peak load");
        renamed.FormulaName.Should().Be("peak");
        (await CreateAsync("peak", source.FormulaName, key)).Should().Be(pending);

        using var inputRename = await Client.PutAsJsonAsync($"/api/v1/series/{source.Id}/display-name",
            new { displayName = "Original" });
        inputRename.EnsureSuccessStatusCode();
        await ImportAsync("Load", "2024-01-01T00:00:00Z,5");
        (await RunAsync()).Should().BeTrue();
        Guid version = (await FindAsync("Peak load")).CurrentVersionId!.Value;
        using var archive = await Client.PostAsync($"{url}/archive", null);
        archive.EnsureSuccessStatusCode();
        (await archive.Content.ReadFromJsonAsync<SeriesSummary>())!.Archived.Should().BeTrue();
        await _fixture.RestartAsync();

        const string search = "/api/v1/series?search=peak";
        (await Client.GetFromJsonAsync<Library>(search))!.Items.Should().BeEmpty();
        var all = await Client.GetFromJsonAsync<Library>(search + "&includeArchived=true");
        all!.Items.Single().Archived.Should().BeTrue();
        (await OriginAsync(pending.SeriesId, version)).Inputs.Should().Equal(Version(source));
        var window = await Client.GetFromJsonAsync<SheetWindow>($"{url}/window?version={version}");
        window!.Columns.Single().Archived.Should().BeTrue();
        window.Rows.Single().Values[pending.SeriesId].Should().Be(1);
        using var reserved = await CreateRequestAsync("peak", source.FormulaName, Guid.NewGuid());
        reserved.StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await FindAsync("peak")).FormulaName.Should().Be("peak_a");
    }

    [Fact]
    public async Task RenameRespectsInFlightImportsAndArchiveBlocksNewUpdates()
    {
        var series = await ImportAsync("Original");
        string url = $"/api/v1/series/{series.Id}";
        var imports = new SourceImports(Database);
        var reservation = await imports.ReserveAsync(Guid.NewGuid(),
            new SourceDescription("Reserved", TimeSeries.Granularity.Hour), CancellationToken.None);
        using var rename = await Client.PutAsJsonAsync($"{url}/display-name", new { displayName = "Reserved" });
        rename.StatusCode.Should().Be(HttpStatusCode.Conflict);
        await imports.FailAsync(reservation!.AttemptId, "Cancelled");
        using var archive = await Client.PostAsync($"{url}/archive", null);
        archive.EnsureSuccessStatusCode();
        using var archivedRename = await Client.PutAsJsonAsync($"{url}/display-name", new { displayName = "Changed" });
        archivedRename.StatusCode.Should().Be(HttpStatusCode.Conflict);
        using var update = SourceVersion.Request(series.Id, series.CurrentVersionId!.Value, "Replacement", OnePoint);
        using var rejected = await Client.SendAsync(update);
        rejected.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await Client.GetFromJsonAsync<SeriesSummary>(url))!.Should().Be(series with { Archived = true });
    }
}
