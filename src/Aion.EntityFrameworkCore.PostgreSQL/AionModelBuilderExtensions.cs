using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Aion.EntityFrameworkCore.PostgreSQL;

/// <summary>Configures Aion time series storage in a consumer's PostgreSQL EF Core model.</summary>
public static class AionModelBuilderExtensions
{
    private const string DefaultStorageAnnotation = "Aion:DefaultSeriesStorage";

    /// <summary>Maps series headers and both storage layouts for use in consumer migrations.</summary>
    /// <param name="modelBuilder">The model builder from the consumer's context.</param>
    /// <param name="configure">Optional configuration for the default storage layout.</param>
    /// <returns>The same model builder.</returns>
    public static ModelBuilder UseAionTimeSeries(this ModelBuilder modelBuilder,
        Action<AionTimeSeriesOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        var options = new AionTimeSeriesOptions();
        configure?.Invoke(options);
        if (!Enum.IsDefined(options.DefaultStorage))
            throw new ArgumentOutOfRangeException(nameof(configure), options.DefaultStorage, "Unknown series storage layout.");

        modelBuilder.HasAnnotation(DefaultStorageAnnotation, (int)options.DefaultStorage);

        modelBuilder.Entity<SeriesHeader>(header =>
        {
            header.ToTable("aion_series");
            header.HasKey(series => series.Id);
            header.Property(series => series.Id).HasColumnName("id").ValueGeneratedNever();
            header.Property(series => series.Granularity).HasColumnName("granularity");
            header.Property(series => series.TimeZoneId).HasColumnName("time_zone_id");
            header.Property(series => series.Storage).HasColumnName("storage");
            header.Property(series => series.ChunkSize).HasColumnName("chunk_size").HasDefaultValue(SeriesHeader.SlotsPerChunk);
            header.Property(series => series.IsUtcRollup).HasColumnName("is_utc_rollup");
        });

        modelBuilder.Entity<SeriesChunk>(chunk =>
        {
            chunk.ToTable("aion_series_chunks");
            chunk.HasKey(row => new { row.SeriesId, row.ChunkStart });
            chunk.HasOne<SeriesHeader>().WithMany().HasForeignKey(row => row.SeriesId).OnDelete(DeleteBehavior.Cascade);
            chunk.Property(row => row.SeriesId).HasColumnName("series_id");
            chunk.Property(row => row.ChunkStart).HasColumnName("chunk_start").HasColumnType("timestamp with time zone");
            chunk.Property(row => row.Values).HasColumnName("values").HasColumnType("double precision[]")
                .UseCompressionMethod("lz4");
        });

        modelBuilder.Entity<SeriesPoint>(point =>
        {
            point.ToTable("aion_series_points");
            point.HasKey(row => new { row.SeriesId, row.Timestamp });
            point.HasOne<SeriesHeader>().WithMany().HasForeignKey(row => row.SeriesId).OnDelete(DeleteBehavior.Cascade);
            point.Property(row => row.SeriesId).HasColumnName("series_id");
            point.Property(row => row.Timestamp).HasColumnName("timestamp").HasColumnType("timestamp with time zone");
            point.Property(row => row.Value).HasColumnName("value");
        });

        return modelBuilder;
    }

    internal static SeriesStorage GetDefaultStorage(IModel model) =>
        model.FindAnnotation(DefaultStorageAnnotation)?.Value is int storage
            ? (SeriesStorage)storage
            : throw new InvalidOperationException("Configure the context model with UseAionTimeSeries.");
}
