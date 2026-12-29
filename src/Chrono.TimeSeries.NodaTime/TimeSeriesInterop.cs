using System.Numerics;
using NodaTime;

namespace Chrono.TimeSeries.NodaTime;

/// <summary>As methods share a live Chrono owner. To methods make independent copies without rebucketing.</summary>
public static class TimeSeriesInterop
{
    /// <summary>Shares the mutable native series with a NodaTime view in constant time.</summary>
    public static NodaTimeSeries<T> AsNodaTimeSeries<T>(this TimeSeries<T> source) where T : struct, INumber<T> =>
        new(source ?? throw new ArgumentNullException(nameof(source)));

    /// <summary>Shares the mutable NodaTime series with a native view in constant time.</summary>
    public static TimeSeries<T> AsDateTimeOffsetSeries<T>(this NodaTimeSeries<T> source) where T : struct, INumber<T> =>
        (source ?? throw new ArgumentNullException(nameof(source))).Source;

    /// <summary>Shares a read-only Chrono owner without exposing a mutable series.</summary>
    public static IReadOnlyNodaTimeSeries<T> AsNodaTimeSeries<T>(this IReadOnlyTimeSeries<T> source)
        where T : struct, INumber<T> => source switch
    {
        null => throw new ArgumentNullException(nameof(source)),
        IMetadataView<T> view => view.Data.AsNodaTimeSeries(),
        IReadOnlyStepwiseTimeSeries<T> bounded => bounded.AsNodaTimeSeries(),
        TimeSeries<T> series => new ReadOnlyNodaView<T>(series.AsNodaTimeSeries()),
        ReadOnlyNativeView<T> view => new ReadOnlyNodaView<T>(view.Source.AsNodaTimeSeries()),
        _ => throw new NotSupportedException("A live view requires Chrono storage. Use ToNodaTimeSeries to copy.")
    };

    /// <summary>Shares a read-only Chrono owner without exposing a mutable series.</summary>
    public static IReadOnlyTimeSeries<T> AsDateTimeOffsetSeries<T>(this IReadOnlyNodaTimeSeries<T> source)
        where T : struct, INumber<T> => source switch
    {
        null => throw new ArgumentNullException(nameof(source)),
        IReadOnlyNodaStepwiseTimeSeries<T> bounded => bounded.AsDateTimeOffsetSeries(),
        NodaTimeSeries<T> series => new ReadOnlyNativeView<T>(series.Source),
        ReadOnlyNodaView<T> view => new ReadOnlyNativeView<T>(view.Source.Source),
        _ => throw new NotSupportedException("A live view requires Chrono storage. Use ToDateTimeOffsetSeries to copy.")
    };

    /// <summary>Copies observations, grid and calendar rules into an independent NodaTime series.</summary>
    public static NodaTimeSeries<T> ToNodaTimeSeries<T>(this IReadOnlyTimeSeries<T> source) where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source is IMetadataView<T> viewWithMetadata)
            return viewWithMetadata.Data.ToNodaTimeSeries();
        var owner = source switch
        {
            TimeSeries<T> series => series,
            ReadOnlyNativeView<T> view => view.Source,
            IReadOnlyStepwiseTimeSeries<T> bounded => StepwiseSeriesInterop.TryGetStorage(bounded),
            _ => null
        };
        return new(owner?.Snapshot() ?? Copy(source.Period, source.AlignMode, source.Profile,
            source.CalendarId, source.GetPoints()));
    }

    /// <summary>Copies observations, grid and calendar rules into an independent native series.</summary>
    public static TimeSeries<T> ToDateTimeOffsetSeries<T>(this IReadOnlyNodaTimeSeries<T> source)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(source);
        var owner = source switch
        {
            NodaTimeSeries<T> series => series.Source,
            ReadOnlyNodaView<T> view => view.Source.Source,
            IReadOnlyNodaStepwiseTimeSeries<T> bounded => StepwiseSeriesInterop.TryGetStorage(bounded),
            _ => null
        };
        return owner?.Snapshot() ?? Copy(source.Period, source.AlignMode, source.Profile,
            source.CalendarId, source.GetPoints().Select(point =>
                new TimeSeriesPoint<T>(InstantConversion.ToNative(point.Timestamp), point.Value)));
    }

    private static TimeSeries<T> Copy<T>(Granularity period, AlignMode alignment, TimeSeriesProfile profile,
        string? calendarId, IEnumerable<TimeSeriesPoint<T>> points) where T : struct, INumber<T>
    {
        if (calendarId is not null)
            throw new NotSupportedException("Cannot reconstruct third-party calendar rules from an identifier.");
        var copy = TimeSeries<T>.Create(period, new TimeSeriesOptions { Profile = profile, AlignMode = alignment });
        DateTimeOffset? previous = null;
        foreach (var point in points)
        {
            if (point.Timestamp <= previous || !PeriodGrid.IsAligned(point.Timestamp, period))
                throw new ArgumentException("Expected strictly ordered, aligned observations.", nameof(points));
            copy.Set(point.Timestamp, point.Value);
            previous = point.Timestamp;
        }
        return copy;
    }

    // Returning the owner as an interface would let callers recover mutation rights with a cast.
    private sealed class ReadOnlyNodaView<T>(NodaTimeSeries<T> source) : IReadOnlyNodaTimeSeries<T>
        where T : struct, INumber<T>
    {
        internal NodaTimeSeries<T> Source { get; } = source;
        public Granularity Period => Source.Period;
        public TimeSeriesProfile Profile => Source.Profile;
        public AlignMode AlignMode => Source.AlignMode;
        public string? CalendarId => Source.CalendarId;
        public string? CalendarVersion => Source.CalendarVersion;
        public int Count => Source.Count;
        public Instant MinDate => Source.MinDate;
        public Instant MaxDate => Source.MaxDate;
        public T this[Instant timestamp] => Source[timestamp];
        public bool TryGetValue(Instant timestamp, out T value) => Source.TryGetValue(timestamp, out value);
        public DateTimeZone TimeZone => Source.TimeZone;
        public IEnumerable<NodaTimeSeriesPoint<T>> GetPoints() => Source.GetPoints();
        public IEnumerable<ZonedTimeSeriesPoint<T>> GetZonedPoints() => Source.GetZonedPoints();
        public IEnumerable<T> GetValues() => Source.GetValues();
    }

    private sealed class ReadOnlyNativeView<T>(TimeSeries<T> source) : IReadOnlyTimeSeries<T>
        where T : struct, INumber<T>
    {
        internal TimeSeries<T> Source { get; } = source;
        public Granularity Period => Source.Period;
        public TimeSeriesProfile Profile => Source.Profile;
        public AlignMode AlignMode => Source.AlignMode;
        public string? CalendarId => Source.CalendarId;
        public string? CalendarVersion => Source.CalendarVersion;
        public int Count => Source.Count;
        public DateTimeOffset MinDate => Source.MinDate;
        public DateTimeOffset MaxDate => Source.MaxDate;
        public T this[DateTimeOffset timestamp] => Source[timestamp];
        public bool TryGetValue(DateTimeOffset timestamp, out T value) => Source.TryGetValue(timestamp, out value);
        public TimeZoneInfo? TimeZone => Source.TimeZone;
        public IEnumerable<TimeSeriesPoint<T>> GetPoints() => Source.GetPoints();
        public IEnumerable<TimeSeriesPoint<T>> GetUtcPoints() => Source.GetUtcPoints();
        public IEnumerable<T> GetValues() => Source.GetValues();
    }
}
