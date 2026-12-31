// Store an hourly history as chunks and a live feed as points in a temporary database.
// Usage: AION_POSTGRES="Host=localhost;Username=postgres;Password=..." dotnet run --project examples/PostgreSQL
using Aion;
using Aion.EntityFrameworkCore.PostgreSQL;
using Microsoft.EntityFrameworkCore;
using Npgsql;

var connectionString = args.FirstOrDefault() ?? Environment.GetEnvironmentVariable("AION_POSTGRES")
    ?? throw new InvalidOperationException("Pass a PostgreSQL connection string or set AION_POSTGRES.");
var connection = new NpgsqlConnectionStringBuilder(connectionString) { Database = $"aion_example_{Guid.NewGuid():N}" };
var options = new DbContextOptionsBuilder<MeterContext>().UseNpgsql(connection.ConnectionString).Options;

await using var db = new MeterContext(options);
// Applications normally apply migrations. The example creates and drops its own database.
await db.Database.EnsureCreatedAsync();
try
{
    var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    // History: two days of hourly readings with a gap, stored as chunks by default.
    var history = TimeSeries<double>.Create(Granularity.Hour);
    for (var hour = 0; hour < 48; hour++)
    {
        if (hour is not (5 or 6))
            history.Set(start.AddHours(hour), hour % 24);
    }
    var historyId = Guid.NewGuid();
    await db.SaveSeriesAsync(historyId, history);
    db.Meters.Add(new Meter { Name = "Plant A", SeriesId = historyId });
    await db.SaveChangesAsync();

    // Fill the gap. The update uses the recorded layout.
    await db.UpsertPointsAsync(historyId, [new(start.AddHours(5), 5), new(start.AddHours(6), 6)]);
    var firstDay = await db.LoadSeriesAsync(historyId, start, start.AddDays(1))
        ?? throw new InvalidOperationException("The history was not stored.");
    Console.WriteLine($"Plant A, first day: {firstDay.Count} hours, 06:00 = {firstDay[start.AddHours(6)]}");

    // Live feed: frequent small appends suit one row per point.
    var feedId = Guid.NewGuid();
    await db.SaveSeriesAsync(feedId, TimeSeries<double>.Create(Granularity.FiveMinutes), SeriesStorage.Points);
    for (var step = 0; step < 3; step++)
        await db.UpsertPointsAsync(feedId, [new(start.AddMinutes(5 * step), 10 + step)]);
    var feed = await db.LoadSeriesAsync(feedId) ?? throw new InvalidOperationException("The feed was not stored.");
    Console.WriteLine($"Live feed: {feed.Count} points, latest = {feed[start.AddMinutes(10)]}");

    foreach (var header in await db.Set<SeriesHeader>().OrderBy(header => header.Storage).ToListAsync())
        Console.WriteLine($"Series {header.Id}: {header.Storage}, {header.Granularity}");

    // Series writes take part in the caller's transaction.
    await using (var transaction = await db.Database.BeginTransactionAsync())
    {
        await db.SaveSeriesAsync(historyId, TimeSeries<double>.Create(Granularity.Hour));
        await transaction.RollbackAsync();
    }
    var restored = await db.LoadSeriesAsync(historyId);
    Console.WriteLine($"After rollback: {restored?.Count} hours");

    // Expand chunk arrays in SQL. The slot is the one-based offset within the chunk.
    var peaks = await db.Database.SqlQuery<ChunkValue>($"""
        SELECT chunk.chunk_start AS "ChunkStart", element.slot AS "Slot", element.value AS "Value"
        FROM aion_series_chunks AS chunk
        CROSS JOIN LATERAL unnest(chunk."values") WITH ORDINALITY AS element(value, slot)
        WHERE chunk.series_id = {historyId} AND element.value >= 22
        ORDER BY element.slot
        """).ToListAsync();
    foreach (var peak in peaks)
        Console.WriteLine($"Chunk {peak.ChunkStart:O}, slot {peak.Slot}: {peak.Value}");
}
finally
{
    await db.Database.EnsureDeletedAsync();
}

public sealed class MeterContext(DbContextOptions<MeterContext> options) : DbContext(options)
{
    public DbSet<Meter> Meters => Set<Meter>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.UseAionTimeSeries();
        modelBuilder.Entity<Meter>().HasOne<SeriesHeader>().WithMany().HasForeignKey(meter => meter.SeriesId);
    }
}

public sealed class Meter
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public Guid SeriesId { get; set; }
}

public sealed record ChunkValue(DateTime ChunkStart, long Slot, double Value);
