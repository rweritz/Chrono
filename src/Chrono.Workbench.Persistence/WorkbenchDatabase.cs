using Npgsql;

namespace Chrono.Workbench.Persistence;

public static class WorkbenchDatabase
{
    public static NpgsqlDataSource CreateDataSource(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("The workbench database connection is missing.");
        }

        // The beginning of year 1 is a valid observation, not PostgreSQL negative infinity.
        AppContext.SetSwitch("Npgsql.DisableDateTimeInfinityConversions", true);
        return NpgsqlDataSource.Create(connectionString);
    }

    // Take the lock before reading graph or name state. A subsequent statement
    // then sees changes committed by a competing writer while this one waited.
    internal static async Task LockWorkspaceAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, CancellationToken token)
    {
        await using var command = new NpgsqlCommand("SELECT id FROM workspace FOR UPDATE", connection, transaction);
        await command.ExecuteScalarAsync(token);
    }
}
