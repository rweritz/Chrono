using System.Numerics;

namespace Aion;

internal interface ISeriesView<T> : IViewOf<IReadOnlyTimeSeries<T>> where T : struct, INumber<T>;

/// <summary>Attaches application properties to read-only time series.</summary>
public static class TimeSeriesMetadata
{
    /// <summary>Creates a live view without reading or copying observations or cloning metadata.</summary>
    public static TimeSeries<T, TMetadata> WithMetadata<T, TMetadata>(
        this IReadOnlyTimeSeries<T> data, TMetadata metadata) where T : struct, INumber<T> =>
        new(data, metadata);
}

/// <summary>A live read-only view. Arithmetic intersects timestamps and returns plain series.</summary>
public sealed class TimeSeries<T, TMetadata>(IReadOnlyTimeSeries<T> data, TMetadata metadata)
    : IReadOnlyTimeSeries<T>, ISeriesView<T> where T : struct, INumber<T>
{
    /// <summary>The original data, including any subsequent writes.</summary>
    public IReadOnlyTimeSeries<T> Data { get; } = data ?? throw new ArgumentNullException(nameof(data));

    /// <summary>The caller's properties, stored once for the view.</summary>
    public TMetadata Metadata { get; } = metadata;

    /// <inheritdoc/>
    public Granularity Granularity => Data.Granularity;
    /// <inheritdoc/>
    public TimeSeriesProfile Profile => Data.Profile;
    /// <inheritdoc/>
    public TimeZoneInfo? TimeZone => Data.TimeZone;
    /// <inheritdoc/>
    public string CalendarId => Data.CalendarId;
    /// <inheritdoc/>
    public string? CalendarVersion => Data.CalendarVersion;
    /// <inheritdoc/>
    public int Count => Data.Count;
    /// <inheritdoc/>
    public DateTimeOffset MinDate => Data.MinDate;
    /// <inheritdoc/>
    public DateTimeOffset MaxDate => Data.MaxDate;
    /// <inheritdoc/>
    public T this[DateTimeOffset timestamp] => Data[timestamp];
    /// <inheritdoc/>
    public bool TryGetValue(DateTimeOffset timestamp, out T value) => Data.TryGetValue(timestamp, out value);
    /// <inheritdoc/>
    public IEnumerable<TimeSeriesPoint<T>> GetZonedPoints() => Data.GetZonedPoints();
    /// <inheritdoc/>
    public IEnumerable<TimeSeriesPoint<T>> GetUtcPoints() => Data.GetUtcPoints();
    /// <inheritdoc/>
    public IEnumerable<T> GetValues() => Data.GetValues();

    /// <summary>Adds matching observations.</summary>
    public static TimeSeries<T> operator +(TimeSeries<T, TMetadata> left, TimeSeries<T, TMetadata> right) =>
        left.Combine(right, new AddOperator<T>());

    /// <summary>Subtracts matching observations.</summary>
    public static TimeSeries<T> operator -(TimeSeries<T, TMetadata> left, TimeSeries<T, TMetadata> right) =>
        left.Combine(right, new SubtractOperator<T>());

    /// <summary>Multiplies matching observations.</summary>
    public static TimeSeries<T> operator *(TimeSeries<T, TMetadata> left, TimeSeries<T, TMetadata> right) =>
        left.Combine(right, new MultiplyOperator<T>());

    /// <summary>Divides matching observations.</summary>
    public static TimeSeries<T> operator /(TimeSeries<T, TMetadata> left, TimeSeries<T, TMetadata> right) =>
        left.Combine(right, new DivideOperator<T>());

    private bool IsUtc => TimeZone is { } zone && zone.HasSameRules(TimeZoneInfo.Utc);

    private TimeSeries<T> Combine<TOp>(TimeSeries<T, TMetadata> other, TOp op)
        where TOp : struct, INumericOperator<T> =>
        MetadataViews.Combine(
            MetadataViews.Unwrap(Data) as TimeSeries<T>, Granularity, IsUtc, Points(this),
            MetadataViews.Unwrap(other.Data) as TimeSeries<T>, other.Granularity, other.IsUtc, Points(other),
            static timestamp => timestamp.UtcTicks, op);

    private static IEnumerable<(DateTimeOffset, T)> Points(IReadOnlyTimeSeries<T> series)
    {
        foreach (var point in series.GetUtcPoints())
            yield return (point.Timestamp, point.Value);
    }
}
