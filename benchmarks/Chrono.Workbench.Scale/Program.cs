using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Chrono.Workbench.Persistence;
using Npgsql;

#if DEBUG
Console.Error.WriteLine("Run the scale workload with -c Release.");
return 1;
#else
if (args is not (["seed" or "measure"] or ["seed" or "measure", "--smoke"]))
{
    Console.Error.WriteLine("Specify seed or measure, optionally followed by --smoke.");
    return 1;
}

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
var connection = Environment.GetEnvironmentVariable("CHRONO_SCALE_DATABASE")
    ?? throw new InvalidOperationException("Set CHRONO_SCALE_DATABASE to a dedicated test database.");
await using var database = NpgsqlDataSource.Create(connection);
var fixture = new Fixture(database, args.Length == 2 ? 1_000 : 100_000);
await using (var settings = database.CreateCommand("""
    SELECT json_object_agg(name, current_setting(name))::text FROM pg_settings
    WHERE name IN ('server_version','shared_buffers','work_mem','fsync','synchronous_commit',
                   'full_page_writes','wal_level','max_wal_size','jit')
    """))
{
    Report.Write("environment", new
    {
        phase = args[0], utc = DateTime.UtcNow, runtime = RuntimeInformation.FrameworkDescription,
        os = RuntimeInformation.OSDescription, cpus = Environment.ProcessorCount,
        seed = Fixture.Seed, fixture.Points, fixture.Slots,
        postgres = JsonSerializer.Deserialize<object>((string)(await settings.ExecuteScalarAsync())!)
    });
}

if (args[0] == "seed")
{
    await using var check = database.CreateCommand("""
        SELECT count(*) FROM pg_tables WHERE schemaname = current_schema()
        """);
    if ((long)(await check.ExecuteScalarAsync())! != 0)
        throw new InvalidOperationException("Seed requires a fresh dedicated database.");
}
await WorkbenchSchema.ApplyAsync(database);
await Report.StorageAsync(database, "before");
if (args[0] == "seed")
    await fixture.SeedAsync();
else
    await fixture.MeasureAsync();
await Report.StorageAsync(database, "after");
Report.Write("passed", new { phase = args[0] });
return 0;
#endif

internal static class Report
{
    private static readonly Stopwatch Clock = Stopwatch.StartNew();

    public static void Write(string name, object data)
    {
        using var process = Process.GetCurrentProcess();
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            name, elapsedMs = Clock.ElapsedMilliseconds, peakRssBytes = process.PeakWorkingSet64,
            allocatedBytes = GC.GetTotalAllocatedBytes(), data
        }));
    }

    public static async Task StorageAsync(NpgsqlDataSource database, string phase)
    {
        await using var command = database.CreateCommand("""
            SELECT pg_database_size(current_database()), pg_total_relation_size('time_series_point'),
                   count(*), coalesce(sum(point_count), 0)::bigint FROM time_series_version
            """);
        await using var reader = await command.ExecuteReaderAsync();
        await reader.ReadAsync();
        Write("storage", new
        {
            phase, databaseBytes = reader.GetInt64(0), pointsWithIndexesBytes = reader.GetInt64(1),
            versions = reader.GetInt64(2), publishedPoints = reader.GetInt64(3)
        });
    }
}
