# Aion.EntityFrameworkCore.PostgreSQL (preview)

Store native `TimeSeries<double>` values in PostgreSQL through your own EF Core 10 context configured with Npgsql. PostgreSQL 14 or later is required for LZ4 column compression. This feature is in preview.

Once an [Aion release](https://github.com/rweritz/aion/releases) includes this package, install it from NuGet. To select a specific published version, including a prerelease, pass `--version` with that version.

```sh
dotnet add package Aion.EntityFrameworkCore.PostgreSQL
```

## Add the tables to your context

Call `UseAionTimeSeries` in `OnModelCreating`. Application entities can reference a stored series through a foreign key to `SeriesHeader`.

```csharp
using Aion.EntityFrameworkCore.PostgreSQL;
using Microsoft.EntityFrameworkCore;

var options = new DbContextOptionsBuilder<MeasurementContext>()
    .UseNpgsql("Host=localhost;Database=measurements;Username=postgres")
    .Options;
using var db = new MeasurementContext(options);

// Building the model and the schema script needs no server.
var schema = db.Database.GenerateCreateScript();
Console.WriteLine(schema.Contains("aion_series_chunks")); // True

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

Create and apply a migration for the consumer context as usual. It includes `aion_series`, `aion_series_chunks` and `aion_series_points`. Query those entities with `Set<SeriesHeader>()`, `Set<SeriesChunk>()` or `Set<SeriesPoint>()`.

Chunks are the default. Use `modelBuilder.UseAionTimeSeries(options => options.DefaultStorage = SeriesStorage.Points)` to change it for new series. Both tables are always mapped, so changing the default needs no migration. Each series header records its layout. Chunks group 1,024 slots per aligned window. The array can omit trailing gaps, and a null element is a gap rather than an observation.

## Save, load and update series

The examples below take a context connected to a database with the schema applied.

```csharp
using Aion;
using Aion.EntityFrameworkCore.PostgreSQL;
using Microsoft.EntityFrameworkCore;

async Task StoreHistoryAsync(DbContext db, Guid id)
{
    var start = DateTimeOffset.UnixEpoch;
    var history = TimeSeries<double>.Create(Granularity.Hour);
    history.Set(start, 0);
    history.Set(start.AddHours(2), 3);

    await db.SaveSeriesAsync(id, history);
    var day = await db.LoadSeriesAsync(id, start, start.AddDays(1));
    await db.UpsertPointsAsync(id, [new(start.AddHours(1), 2)]);
    await db.DeleteSeriesAsync(id);
}

async Task StoreFeedAsync(DbContext db, Guid feedId, TimeSeries<double> feed)
{
    // Override the context default for one series.
    await db.SaveSeriesAsync(feedId, feed, SeriesStorage.Points);
}
```

`SaveSeriesAsync` replaces observations with binary `COPY` and keeps the existing layout unless you pass another one, such as `SeriesStorage.Points`. An explicit layout converts the series in the same transaction. Use chunks for bulk history on canonical UTC grids or on zoned grids through the hour. Use points for frequent small appends, irregular series and zoned series from half-days onward. Saving those as chunks throws an exception that names `SeriesStorage.Points`. Calendars must use native `TimeZoneInfo` rules resolvable by ID. Timestamps finer than PostgreSQL's microsecond precision cannot be written.

NodaTime timestamp API parity intentionally does not extend to this companion package. NodaTime series are outside its scope, and saving a series with a NodaTime calendar is rejected even through a native view.

`LoadSeriesAsync` returns the half-open range `[from, to)` with either endpoint optional. It restores the granularity, zone and gaps. It returns `null` for a missing ID, which is distinct from an existing empty series. `UpsertPointsAsync` atomically inserts or replaces the supplied observations in the series' recorded layout without removing other points. For duplicate timestamps the last value wins. It throws for a missing ID. `DeleteSeriesAsync` does nothing for a missing ID and otherwise deletes the header and its observations. Consumer foreign keys still apply.

## Transactions

The write methods execute immediately on the context connection. They do not wait for `SaveChangesAsync` or update tracked EF entities. They join an existing EF transaction or create their own when none exists. Begin a transaction to commit or roll back series writes together with your application's changes.

```csharp
using Aion;
using Aion.EntityFrameworkCore.PostgreSQL;
using Microsoft.EntityFrameworkCore;

async Task ImportAsync(MeasurementContext db, TimeSeries<double> history)
{
    await using var transaction = await db.Database.BeginTransactionAsync();
    var id = Guid.NewGuid();
    await db.SaveSeriesAsync(id, history);
    db.Add(new Measurement { SeriesId = id });
    await db.SaveChangesAsync();
    await transaction.CommitAsync();
}
```

## Evaluate formulas from the database

With the `Aion.Formulas` package, compile a formula using stored series IDs as bindings and evaluate it without loading full series.

```csharp
using Aion;
using Aion.EntityFrameworkCore.PostgreSQL;
using Aion.Formulas;
using Microsoft.EntityFrameworkCore;

async Task PrintNetAsync(DbContext db, Guid loadId, Guid solarId, DateTimeOffset from, DateTimeOffset to)
{
    var plan = FormulaEngine.FromBindings([
        new FormulaBinding(loadId, "load", granularity: Granularity.Hour),
        new FormulaBinding(solarId, "solar", granularity: Granularity.Hour)
    ]).Compile("sum(load - solar, 1d)");

    await foreach (var point in FormulaEngine.EvaluateAsync(plan, db.CreateSeriesDataSource(), from, to))
        Console.WriteLine($"{point.Timestamp:O}: {point.Value}");
}
```

The source reads either layout or a mix, applies `[from, to)` to the inputs and keeps observations at the same instant in one page. Missing series IDs are treated as empty inputs. Each page uses the context's current transaction or its own read snapshot. Use a repeatable-read transaction for a consistent view across pages, and keep the context alive until enumeration ends.

## Query chunk values in SQL

Expand the array with `unnest`. `slot` is the one-based slot offset within the chunk, not a timestamp.

```sql
SELECT chunk.series_id, chunk.chunk_start, element.slot, element.value
FROM aion_series_chunks AS chunk
CROSS JOIN LATERAL unnest(chunk."values") WITH ORDINALITY AS element(value, slot)
WHERE element.value IS NOT NULL;
```
