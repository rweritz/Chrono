namespace Aion.EntityFrameworkCore.PostgreSQL;

/// <summary>Configures the default layout for new series in a consumer's context.</summary>
public sealed class AionTimeSeriesOptions
{
    /// <summary>Gets or sets the layout used when a new series does not specify one. Defaults to chunks.</summary>
    public SeriesStorage DefaultStorage { get; set; } = SeriesStorage.Chunks;
}
