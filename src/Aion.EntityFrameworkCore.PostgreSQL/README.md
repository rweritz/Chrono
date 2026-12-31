# Aion.EntityFrameworkCore.PostgreSQL (preview)

Map Aion time series in an EF Core 10 context configured with Npgsql. PostgreSQL 14 or later is required for LZ4 column compression.

```csharp
using Aion.EntityFrameworkCore.PostgreSQL;
using Microsoft.EntityFrameworkCore;

public sealed class MeasurementContext(DbContextOptions<MeasurementContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.UseAionTimeSeries();
        modelBuilder.Entity<Measurement>()
            .HasOne<SeriesHeader>()
            .WithMany()
            .HasForeignKey(measurement => measurement.SeriesId);
    }
}

public sealed class Measurement
{
    public int Id { get; set; }
    public Guid SeriesId { get; set; }
}
```

Create and apply a migration for the consumer context as usual. It includes `aion_series`, `aion_series_chunks`, and `aion_series_points`. Query those entities with `Set<SeriesHeader>()`, `Set<SeriesChunk>()`, or `Set<SeriesPoint>()`.

Chunks are the default. Use `modelBuilder.UseAionTimeSeries(options => options.DefaultStorage = SeriesStorage.Points)` to change it for new series without changing the schema. Each series header records the layout. Chunks group 1,024 slots per aligned window; the array can omit trailing gaps, and a null element is a gap rather than an observation.

```csharp
using Aion;
using Aion.EntityFrameworkCore.PostgreSQL;

var id = Guid.NewGuid();
var start = DateTimeOffset.UnixEpoch;
var history = TimeSeries<double>.Create(Granularity.Hour);
history.Set(start, 0);
history.Set(start.AddHours(2), 3);

await db.SaveSeriesAsync(id, history);
var day = await db.LoadSeriesAsync(id, start, start.AddDays(1));
await db.UpsertPointsAsync(id, [new(start.AddHours(1), 2)]);
await db.DeleteSeriesAsync(id);
```

`SaveSeriesAsync` replaces observations with binary `COPY` and keeps the existing layout unless you pass another one, such as `SeriesStorage.Points`. An explicit layout converts the series in the same transaction. Use chunks for bulk history on canonical UTC grids or on zoned grids through the hour. Use points for frequent small appends, irregular series, and zoned series from half-days onward. Calendars must use native `TimeZoneInfo` rules resolvable by ID; timestamps finer than PostgreSQL's microsecond precision cannot be written.

`LoadSeriesAsync` returns the half-open range `[from, to)` with either endpoint optional. It returns `null` for a missing ID, which is distinct from an existing empty series. `UpsertPointsAsync` atomically inserts or replaces the supplied observations without removing other points; for duplicate timestamps the last value wins. It throws for a missing ID. `DeleteSeriesAsync` is a no-op for a missing ID and otherwise deletes the header and its observations; consumer foreign keys still apply.

The write methods execute immediately on the context connection and do not wait for `SaveChangesAsync` or update tracked EF entities. They join an existing EF transaction or create their own when none exists. Use `db.Database.BeginTransactionAsync()` to commit or roll back series writes together with your application's changes.

With the `Aion.Formulas` package, compile a formula using stored series IDs as bindings and evaluate it without loading full series:

```csharp
using Aion;
using Aion.EntityFrameworkCore.PostgreSQL;
using Aion.Formulas;

var plan = FormulaEngine.FromBindings([
    new(loadId, "load", Granularity.Hour),
    new(solarId, "solar", Granularity.Hour)
]).Compile("sum(load - solar, 1d)");

await foreach (var point in FormulaEngine.EvaluateAsync(plan, db.CreateSeriesDataSource(), from, to))
    Console.WriteLine($"{point.Timestamp:O}: {point.Value}");
```

The source reads either layout or a mix, applies `[from, to)` to the inputs, and keeps observations at the same instant in one page. Missing series IDs are treated as empty inputs. Each page uses the context's current transaction or its own read snapshot. Use a repeatable-read transaction for a consistent view across pages, and keep the context alive until enumeration ends.

To inspect chunk values in SQL, expand the array with `unnest`. `slot` is the one-based slot offset within the chunk, not a timestamp.

```sql
SELECT chunk.series_id, chunk.chunk_start, element.slot, element.value
FROM aion_series_chunks AS chunk
CROSS JOIN LATERAL unnest(chunk."values") WITH ORDINALITY AS element(value, slot)
WHERE element.value IS NOT NULL;
```
