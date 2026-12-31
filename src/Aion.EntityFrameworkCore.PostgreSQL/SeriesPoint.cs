namespace Aion.EntityFrameworkCore.PostgreSQL;

/// <summary>An observation in a stored series that uses the points layout.</summary>
public sealed class SeriesPoint
{
    /// <summary>Gets or sets the ID of the series that owns the observation.</summary>
    public Guid SeriesId { get; set; }

    /// <summary>Gets or sets the UTC timestamp of the observation.</summary>
    public DateTime Timestamp { get; set; }

    /// <summary>Gets or sets the observed value.</summary>
    public double Value { get; set; }
}
