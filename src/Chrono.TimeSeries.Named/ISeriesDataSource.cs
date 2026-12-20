using System.Numerics;

namespace Chrono.TimeSeries.Named;

/// <summary>Reads multiple numeric series together in chronological pages.</summary>
public interface ISeriesDataSource<T> where T : struct, INumber<T>
{
    /// <summary>Streams points within the half-open range [from, to), with null for either unbounded end.</summary>
    /// <remarks>
    /// Every page must contain an entry for each requested ID, even when its sequence is empty.
    /// Points within each series must have strictly increasing timestamps. Pages must be ordered
    /// so that every timestamp in one page precedes every timestamp in the next. All points
    /// sharing a timestamp across series must therefore be delivered in the same page.
    /// </remarks>
    IAsyncEnumerable<SeriesBatch<T>> ReadAsync(
        IReadOnlyCollection<Guid> seriesIds,
        DateTimeOffset? from,
        DateTimeOffset? to,
        CancellationToken cancellationToken);
}

/// <summary>A chronological page containing every requested series ID, including empty inputs.</summary>
public sealed record SeriesBatch<T>(IReadOnlyDictionary<Guid, IEnumerable<TimeSeriesPoint<T>>> Inputs)
    where T : struct, INumber<T>;
