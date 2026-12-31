using Npgsql;
using Xunit;

namespace Aion.EntityFrameworkCore.PostgreSQL.Test;

public sealed class PostgreSqlFixture : IAsyncLifetime
{
    private readonly string _databaseName = $"aion_test_{Guid.NewGuid():N}";
    private readonly string _adminConnectionString = Environment.GetEnvironmentVariable("AION_TEST_POSTGRES")
        ?? throw new InvalidOperationException("Set AION_TEST_POSTGRES to a PostgreSQL 14+ connection with CREATEDB.");
    private bool _created;

    public string ConnectionString =>
        new NpgsqlConnectionStringBuilder(_adminConnectionString) { Database = _databaseName }.ConnectionString;

    public async Task InitializeAsync()
    {
        await ExecuteAdminAsync($"CREATE DATABASE {_databaseName}");
        _created = true;
    }

    public async Task DisposeAsync()
    {
        if (_created)
            await ExecuteAdminAsync($"DROP DATABASE {_databaseName} WITH (FORCE)");
    }

    private async Task ExecuteAdminAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_adminConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
