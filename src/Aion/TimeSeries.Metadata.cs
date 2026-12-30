using System.Numerics;

namespace Aion;

internal interface ISeriesView<T> where T : struct, INumber<T>
{
    IReadOnlyTimeSeries<T> Data { get; }
}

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
    public AlignMode AlignMode => Data.AlignMode;
    /// <inheritdoc/>
    public TimeSeriesProfile Profile => Data.Profile;
    /// <inheritdoc/>
    public TimeZoneInfo? TimeZone => Data.TimeZone;
    /// <inheritdoc/>
    public string? CalendarId => Data.CalendarId;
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
    public IEnumerable<TimeSeriesPoint<T>> GetPoints() => Data.GetPoints();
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

    private TimeSeries<T> Combine<TOp>(TimeSeries<T, TMetadata> other, TOp op)
        where TOp : struct, INumericOperator<T>
    {
        static TimeSeries<T>? Storage(IReadOnlyTimeSeries<T> source)
        {
            while (source is ISeriesView<T> view)
                source = view.Data;
            return source is StepwiseTimeSeries<T> bounded ? bounded.Storage : source as TimeSeries<T>;
        }

        if (Storage(Data) is { } left && Storage(other.Data) is { } right)
            return left.Combine(right, MissingValuePolicy.Intersection, op);
        if (Granularity != other.Granularity)
            throw new InvalidOperationException("Granularities must match.");

        if (CalendarId is not null || other.CalendarId is not null)
            throw new InvalidOperationException("Calendar rules must be available to combine zoned observations.");
        var result = Granularity == Granularity.NonStandard
            ? TimeSeries<T>.CreateIrregular()
            : TimeSeries<T>.Create(Granularity, TimeSeriesProfile.Balanced);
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
