namespace Aion.EntityFrameworkCore.PostgreSQL;

/// <summary>A chunk of consecutive slots from a stored series.</summary>
public sealed class SeriesChunk
{
    /// <summary>Gets or sets the ID of the series that owns the chunk.</summary>
    public Guid SeriesId { get; set; }

    /// <summary>Gets or sets the UTC start of the chunk.</summary>
    public DateTime ChunkStart { get; set; }

    /// <summary>Gets or sets the slot values, with null elements for gaps.</summary>
    public double?[] Values { get; set; } = [];
}
