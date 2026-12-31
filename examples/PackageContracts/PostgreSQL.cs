using Aion.EntityFrameworkCore.PostgreSQL;
using Microsoft.EntityFrameworkCore;

// Model building and script generation need no server.
var options = new DbContextOptionsBuilder<MeasurementContext>().UseNpgsql("Host=unused").Options;
using var context = new MeasurementContext(options);
var script = context.Database.GenerateCreateScript();
foreach (var expected in new[] { "aion_series", "aion_series_chunks", "aion_series_points", "COMPRESSION lz4", "measurements" })
{
    if (!script.Contains(expected, StringComparison.Ordinal))
        throw new Exception($"The consumer schema is missing {expected}.");
}
if (context.Set<SeriesHeader>().EntityType.GetTableName() != "aion_series")
    throw new Exception("Series headers are not queryable through the consumer context.");

public sealed class MeasurementContext(DbContextOptions<MeasurementContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.UseAionTimeSeries(series => series.DefaultStorage = SeriesStorage.Points);
        modelBuilder.Entity<Measurement>().ToTable("measurements")
            .HasOne<SeriesHeader>().WithMany().HasForeignKey(measurement => measurement.SeriesId);
    }
}

public sealed class Measurement
{
    public int Id { get; set; }
    public Guid SeriesId { get; set; }
}
