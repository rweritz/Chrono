using System.Numerics;
using NodaTime;

namespace Aion.NodaTime;

internal interface INodaSeriesView<T> where T : struct, INumber<T>
{
    IReadOnlyNodaTimeSeries<T> Data { get; }
}

/// <summary>Attaches application properties to read-only NodaTime series.</summary>
public static class NodaTimeSeriesMetadata
{
    /// <summary>Creates a live view without reading or copying observations or cloning metadata.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="data"/> is null.</exception>
    public static NodaTimeSeries<T, TMetadata> WithMetadata<T, TMetadata>(
        this IReadOnlyNodaTimeSeries<T> data, TMetadata metadata) where T : struct, INumber<T> =>
        new(data, metadata);
}

/// <summary>A live read-only view. Arithmetic intersects timestamps and returns plain series.</summary>
/// <typeparam name="T">The numeric observation type.</typeparam>
/// <typeparam name="TMetadata">The application metadata type.</typeparam>
/// <param name="data">The original series to read.</param>
/// <param name="metadata">The application properties to retain.</param>
/// <exception cref="ArgumentNullException"><paramref name="data"/> is null.</exception>
public sealed class NodaTimeSeries<T, TMetadata>(IReadOnlyNodaTimeSeries<T> data, TMetadata metadata)
    : IReadOnlyNodaTimeSeries<T>, INodaSeriesView<T> where T : struct, INumber<T>
{
    /// <summary>The original data, including any subsequent writes.</summary>
    public IReadOnlyNodaTimeSeries<T> Data { get; } = data ?? throw new ArgumentNullException(nameof(data));

    /// <summary>The caller's properties, stored without cloning.</summary>
    public TMetadata Metadata { get; } = metadata;

    /// <inheritdoc/>
    public Granularity Granularity => Data.Granularity;
    /// <inheritdoc/>
    public TimeSeriesProfile Profile => Data.Profile;
    /// <inheritdoc/>
    public DateTimeZone? TimeZone => Data.TimeZone;
    /// <inheritdoc/>
    public string? CalendarId => Data.CalendarId;
    /// <inheritdoc/>
    public string? CalendarVersion => Data.CalendarVersion;
    /// <inheritdoc/>
    public int Count => Data.Count;
    /// <inheritdoc/>
    public Instant MinDate => Data.MinDate;
    /// <inheritdoc/>
    public Instant MaxDate => Data.MaxDate;
    /// <inheritdoc/>
    public T this[Instant timestamp] => Data[timestamp];
    /// <inheritdoc/>
    public bool TryGetValue(Instant timestamp, out T value) => Data.TryGetValue(timestamp, out value);
    /// <inheritdoc/>
    public IEnumerable<NodaTimeSeriesPoint<T>> GetPoints() => Data.GetPoints();
    /// <inheritdoc/>
    public IEnumerable<ZonedTimeSeriesPoint<T>> GetZonedPoints() => Data.GetZonedPoints();
    /// <inheritdoc/>
    public IEnumerable<T> GetValues() => Data.GetValues();

    /// <summary>Adds matching observations.</summary>
    public static NodaTimeSeries<T> operator +(NodaTimeSeries<T, TMetadata> left, NodaTimeSeries<T, TMetadata> right) =>
        left.Combine(right, new AddOperator<T>());

    /// <summary>Subtracts matching observations.</summary>
    public static NodaTimeSeries<T> operator -(NodaTimeSeries<T, TMetadata> left, NodaTimeSeries<T, TMetadata> right) =>
        left.Combine(right, new SubtractOperator<T>());

    /// <summary>Multiplies matching observations.</summary>
    public static NodaTimeSeries<T> operator *(NodaTimeSeries<T, TMetadata> left, NodaTimeSeries<T, TMetadata> right) =>
        left.Combine(right, new MultiplyOperator<T>());

    /// <summary>Divides matching observations.</summary>
    public static NodaTimeSeries<T> operator /(NodaTimeSeries<T, TMetadata> left, NodaTimeSeries<T, TMetadata> right) =>
        left.Combine(right, new DivideOperator<T>());

    private NodaTimeSeries<T> Combine<TOp>(NodaTimeSeries<T, TMetadata> other, TOp op)
        where TOp : struct, INumericOperator<T>
    {
        if (TimeSeriesInterop.Unwrap(Data) is NodaTimeSeries<T> left &&
            TimeSeriesInterop.Unwrap(other.Data) is NodaTimeSeries<T> right)
            return new(left.Source.Combine(right.Source, MissingValuePolicy.Intersection, op));
        if (Granularity != other.Granularity)
            throw new InvalidOperationException("Granularities must match.");

        if (CalendarId is not null || other.CalendarId is not null)
            throw new InvalidOperationException("Calendar rules must be available to combine zoned observations.");
        var result = Granularity == Granularity.NonStandard
            ? NodaTimeSeries<T>.CreateIrregular()
            : NodaTimeSeries<T>.Create(Granularity, TimeSeriesProfile.Balanced);
        using var a = GetPoints().GetEnumerator();
        using var b = other.GetPoints().GetEnumerator();
        bool hasLeft = a.MoveNext(), hasRight = b.MoveNext();
        while (hasLeft && hasRight)
        {
            int order = a.Current.Timestamp.CompareTo(b.Current.Timestamp);
            if (order == 0)
                result.Set(a.Current.Timestamp, op.Apply(a.Current.Value, b.Current.Value));
            if (order <= 0)
                hasLeft = a.MoveNext();
            if (order >= 0)
                hasRight = b.MoveNext();
        }
        return result;
    }
}
