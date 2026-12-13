using Chrono.Workbench.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Xunit;

namespace Chrono.Workbench.Test;

[CollectionDefinition("Workbench")]
public sealed class WorkbenchCollection : ICollectionFixture<WorkbenchFixture>;

public sealed class WorkbenchFixture : IAsyncLifetime
{
    private readonly string _name = $"chrono_test_{Guid.NewGuid():N}";
    private readonly string _admin = Environment.GetEnvironmentVariable("WORKBENCH_TEST_POSTGRES")
        ?? throw new InvalidOperationException("Set WORKBENCH_TEST_POSTGRES to a PostgreSQL connection with CREATEDB.");
    internal string TestConnection => new NpgsqlConnectionStringBuilder(_admin) { Database = _name }.ConnectionString;
    private WebApplicationFactory<Program>? _api;

    public HttpClient Client { get; private set; } = null!;
    public NpgsqlDataSource Database { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        AppContext.SetSwitch("Npgsql.DisableDateTimeInfinityConversions", true);
        await ExecuteAdminAsync($"CREATE DATABASE {_name}");
        Database = WorkbenchDatabase.CreateDataSource(TestConnection);
        await RestartAsync();
    }

    public async Task RestartAsync()
    {
        if (_api is not null)
            await _api.DisposeAsync();

        await WorkbenchSchema.ApplyAsync(Database);
        _api = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.UseSetting("ConnectionStrings:workbench", TestConnection));
        Client = _api.CreateClient();
    }

    public async Task DisposeAsync()
    {
        if (_api is not null)
            await _api.DisposeAsync();
        if (Database is not null)
        {
            await Database.DisposeAsync();
            await ExecuteAdminAsync($"DROP DATABASE {_name} WITH (FORCE)");
        }
    }

    // Only the disposable database created by this fixture is affected.
    internal async Task SetAvailableAsync(bool available)
    {
        await ExecuteAdminAsync($"ALTER DATABASE {_name} ALLOW_CONNECTIONS {available}");
        if (!available)
            await ExecuteAdminAsync($"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '{_name}'");
    }

    private async Task ExecuteAdminAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_admin);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
