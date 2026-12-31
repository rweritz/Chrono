namespace Aion.EntityFrameworkCore.PostgreSQL;

/// <summary>The PostgreSQL layout of a stored time series.</summary>
public enum SeriesStorage
{
    /// <summary>Store arrays of slots, with null elements for gaps.</summary>
    Chunks = 0,

    /// <summary>Store one row for each observation.</summary>
    Points = 1,
}
