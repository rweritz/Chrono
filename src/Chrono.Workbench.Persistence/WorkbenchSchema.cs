using Npgsql;

namespace Chrono.Workbench.Persistence;

public static class WorkbenchSchema
{
    // Run each embedded migration exactly once, in filename order. A failure rolls
    // back both the schema changes and their journal entries before Aspire exits.
    public static async Task ApplyAsync(NpgsqlDataSource dataSource, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var setup = new NpgsqlCommand("""
            SELECT pg_advisory_xact_lock(hashtext('chrono.workbench.schema'));
            CREATE TABLE IF NOT EXISTS schema_migration (name text PRIMARY KEY);
            """, connection, transaction);
        await setup.ExecuteNonQueryAsync(cancellationToken);

        var assembly = typeof(WorkbenchSchema).Assembly;
        const string prefix = "Chrono.Workbench.Persistence.Migrations.";
        foreach (var resource in assembly.GetManifestResourceNames()
                     .Where(name => name.StartsWith(prefix, StringComparison.Ordinal) && name.EndsWith(".sql", StringComparison.Ordinal))
                     .Order(StringComparer.Ordinal))
        {
            await using var record = new NpgsqlCommand(
                "INSERT INTO schema_migration VALUES ($1) ON CONFLICT DO NOTHING", connection, transaction);
            record.Parameters.AddWithValue(resource[prefix.Length..]);
            if (await record.ExecuteNonQueryAsync(cancellationToken) == 0)
                continue;

            using var reader = new StreamReader(assembly.GetManifestResourceStream(resource)!);
            await using var migration = new NpgsqlCommand(
                await reader.ReadToEndAsync(cancellationToken), connection, transaction);
            await migration.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }
}
