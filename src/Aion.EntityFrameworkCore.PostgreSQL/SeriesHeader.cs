namespace Aion.EntityFrameworkCore.PostgreSQL;

/// <summary>Metadata for a stored series and the principal entity for consumer foreign keys.</summary>
public sealed class SeriesHeader
{
    internal const int SlotsPerChunk = 1024;

    /// <summary>Gets or sets the caller-assigned series ID.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the granularity of the stored series.</summary>
    public Granularity Granularity { get; set; }

    /// <summary>Gets or sets the time zone ID, or null for a series without an explicit zone.</summary>
    public string? TimeZoneId { get; set; }

    /// <summary>Gets or sets the layout used by this series.</summary>
    public SeriesStorage Storage { get; set; }

    /// <summary>Gets or sets the number of slots covered by each chunk.</summary>
    public int ChunkSize { get; set; } = SlotsPerChunk;

    /// <summary>Gets or sets whether the series was produced by a UTC roll-up.</summary>
    public bool IsUtcRollup { get; set; }
}
