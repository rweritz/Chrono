using System.Diagnostics;
using Chrono.TimeSeries;
using Chrono.Workbench.Persistence;
using Npgsql;

internal sealed partial class Fixture(NpgsqlDataSource database, int points)
{
    public const int Seed = 9701;
    private const int SourceCount = 96;
    private const int SeriesCount = 100;
    private static readonly DateTime Start = new(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    public int Points => points;
    public int Slots => points / 10 * 11;

    private static DateTime Time(int slot) => Start.AddMinutes(slot * 5);
    private static bool Missing(int source, int slot) => (slot + Seed + source) % 11 == 0;
    private static int Reading(int source, int slot, bool replaced) =>
        (Seed + 31 * source + 17 * slot) % 1000 + (replaced ? 1000 : 0);

    public async Task SeedAsync()
    {
        var clock = Stopwatch.StartNew();
        var times = new List<double>();
        for (int i = 0; i < SourceCount; i++)
        {
            var started = Stopwatch.GetTimestamp();
            await PublishAsync(i);
            times.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            Console.Error.WriteLine($"Published source {i + 1}/{SourceCount}");
        }
        Report.Write("seed-sources", new { ms = clock.Elapsed.TotalMilliseconds, sourceMs = times });
    }

    private async Task<Guid> PublishAsync(int source, SourceUpdate? update = null)
    {
        var imports = new SourceImports(database);
        var reservation = update is null
            ? await imports.ReserveAsync(Guid.NewGuid(), new($"Source {source}", "kW", Period.FiveMinutes), default)
            : await imports.ReserveUpdateAsync(Guid.NewGuid(), update, default);
        if (reservation?.NewPayloadId is not Guid payload)
            throw new InvalidOperationException("Source reservation failed.");

        using var csv = new MemoryStream();
        using (var writer = new StreamWriter(csv, leaveOpen: true))
        {
            writer.WriteLine("at,value");
            for (int slot = 0; slot < Slots; slot++)
                if (!Missing(source, slot))
                    writer.WriteLine($"{Time(slot):yyyy-MM-ddTHH:mm:ssZ},{Reading(source, slot, update != null)}");
        }
        csv.Position = 0;
        var clock = Stopwatch.StartNew();
        long count = await CsvPointLoader.LoadAsync(database, payload, csv, reservation.Period, "at", "value", default);
        if (update is not null)
            count = await imports.CompletePayloadAsync(payload, update, count, default);
        Require(count == Points, "Unexpected CSV point count.");
        await imports.FinishUploadAsync(reservation.AttemptId, count, default);
        double loadMs = clock.Elapsed.TotalMilliseconds;
        await new SourcePublication(database).PublishAsync(reservation.AttemptId, default);
        if (update is not null)
            Report.Write("replacement", new { source, loadMs, publishMs = clock.Elapsed.TotalMilliseconds - loadMs });
        var result = await imports.GetAsync(reservation.AttemptId, default);
        return result is { Status: "Succeeded", VersionId: Guid version }
            ? version : throw new InvalidOperationException("Source publication failed.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidDataException(message);
    }
}
