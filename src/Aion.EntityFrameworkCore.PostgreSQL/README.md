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

To inspect chunk values in SQL, expand the array with `unnest`. `slot` is the one-based slot offset within the chunk, not a timestamp.

```sql
SELECT chunk.series_id, chunk.chunk_start, element.slot, element.value
FROM aion_series_chunks AS chunk
CROSS JOIN LATERAL unnest(chunk."values") WITH ORDINALITY AS element(value, slot)
WHERE element.value IS NOT NULL;
```
