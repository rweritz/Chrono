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
}
