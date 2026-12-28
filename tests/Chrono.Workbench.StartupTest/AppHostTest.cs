using System.Diagnostics;
using System.Net.Http.Json;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using FluentAssertions;
using Xunit;

namespace Chrono.Workbench.StartupTest;

public class AppHostTest : IAsyncLifetime
{
    private readonly string _volume = $"chrono-startup-{Guid.NewGuid():N}";
    private readonly string _password = Guid.NewGuid().ToString("N");

    [Fact]
    public async Task FailedMigrationPreventsApiAndWorkerFromStarting()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        CancellationToken token = timeout.Token;
        await using var builder = await CreateBuilderAsync(token);
        // PostgreSQL accepts the connection but rejects migration DDL.
        var migrations = builder.Resources.OfType<ProjectResource>().Single(r => r.Name == "migrations");
        builder.CreateResourceBuilder(migrations).WithEnvironment("PGOPTIONS", "-c default_transaction_read_only=on");

        await using var app = await builder.BuildAsync(token);
        await app.StartAsync(token);

        (await MigrationExitCodeAsync(app, token)).Should().NotBe(0);
        foreach (string service in new[] { "api", "worker" })
        {
            string state = await app.ResourceNotifications.WaitForResourceAsync(
                service, [KnownResourceStates.FailedToStart, KnownResourceStates.Running], token);
            state.Should().Be(KnownResourceStates.FailedToStart, $"{service} requires successful migrations");
        }
    }

    [Fact]
    public async Task RestartPreservesSheetAndServesReadsWithoutWorker()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        CancellationToken token = timeout.Token;
        Sheet saved = await SaveSheetOnFirstStartAsync(token);

        await using var restart = await CreateBuilderAsync(token);
        // Keep the worker offline on restart without relying on Aspire's runtime stop command.
        var worker = restart.Resources.OfType<ProjectResource>().Single(r => r.Name == "worker");
        restart.CreateResourceBuilder(worker).WithExplicitStart();

        await using var restarted = await restart.BuildAsync(token);
        await restarted.StartAsync(token);
        (await MigrationExitCodeAsync(restarted, token)).Should().Be(0);
        var resources = restarted.ResourceNotifications;
        await resources.WaitForResourceHealthyAsync("api", token);
        await resources.WaitForResourceHealthyAsync("web", token);
        await resources.WaitForResourceAsync("worker", KnownResourceStates.NotStarted, token);

        foreach (string service in new[] { "api", "web" })
        {
            using var client = restarted.CreateHttpClient(service, "http");
            var sheets = await client.GetFromJsonAsync<Sheet[]>("/api/v1/sheets", token);
            sheets.Should().ContainSingle(sheet => sheet.Id == saved.Id).Which.Should().Be(saved);
            var detail = await client.GetFromJsonAsync<Sheet>($"/api/v1/sheets/{saved.Id}", token);
            detail.Should().Be(saved);
        }
    }

    private async Task<Sheet> SaveSheetOnFirstStartAsync(CancellationToken token)
    {
        await using var builder = await CreateBuilderAsync(token);
        await using var app = await builder.BuildAsync(token);
        await app.StartAsync(token);
        (await MigrationExitCodeAsync(app, token)).Should().Be(0);
        await app.ResourceNotifications.WaitForResourceHealthyAsync("api", token);
        await app.ResourceNotifications.WaitForResourceHealthyAsync("worker", token);

        string title = $"Saved sheet {Guid.NewGuid():N}";
        using var api = app.CreateHttpClient("api", "http");
        using var response = await api.PostAsJsonAsync("/api/v1/sheets", new { title }, token);
        response.StatusCode.Should().Be(System.Net.HttpStatusCode.Created);
        var saved = await response.Content.ReadFromJsonAsync<Sheet>(token);
        saved!.Title.Should().Be(title);
        return saved;
    }

    private static async Task<int> MigrationExitCodeAsync(DistributedApplication app, CancellationToken token)
    {
        var result = await app.ResourceNotifications.WaitForResourceAsync("migrations",
            e => e.Snapshot.ExitCode.HasValue || e.Snapshot.State?.Text == KnownResourceStates.FailedToStart, token);
        result.Snapshot.ExitCode.Should().NotBeNull("the migration process must actually run");
        return result.Snapshot.ExitCode!.Value;
    }

    private Task<IDistributedApplicationTestingBuilder> CreateBuilderAsync(CancellationToken token) =>
        DistributedApplicationTestingBuilder.CreateAsync<Projects.Chrono_Workbench_AppHost>(
            [
                $"--Workbench:DataVolume={_volume}",
                $"--Parameters:postgres-password={_password}",
                "--Aspire:Dcp:WaitForResourceCleanup=true"
            ], token);

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        using var cleanup = Process.Start(new ProcessStartInfo("docker")
        {
            ArgumentList = { "volume", "rm", "--force", _volume },
            UseShellExecute = false
        })!;
        await cleanup.WaitForExitAsync();
        cleanup.ExitCode.Should().Be(0, "the isolated test volume should be released when AppHost shuts down");
    }

    private sealed record Sheet(Guid Id, string Title);
}
