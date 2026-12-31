using System.Numerics;

namespace Aion;

/// <summary>Looks up live series by their application-assigned IDs.</summary>
public interface ISeriesDataLookup<T> where T : struct, INumber<T>
{
    /// <summary>Gets data by ID or throws <see cref="KeyNotFoundException"/>.</summary>
    IReadOnlyTimeSeries<T> GetData(Guid id);
}
