using System.Numerics;
using NodaTime;

namespace Aion.NodaTime;

/// <summary>As methods share a live Aion owner. To methods make independent copies without rebucketing.</summary>
public static class TimeSeriesInterop
{
    /// <summary>Shares the mutable native series with a NodaTime view in constant time.</summary>
    public static NodaTimeSeries<T> AsNodaTimeSeries<T>(this TimeSeries<T> source) where T : struct, INumber<T> =>
        new(source ?? throw new ArgumentNullException(nameof(source)));

    /// <summary>Shares the mutable NodaTime series with a native view in constant time.</summary>
    public static TimeSeries<T> AsDateTimeOffsetSeries<T>(this NodaTimeSeries<T> source) where T : struct, INumber<T> =>
        (source ?? throw new ArgumentNullException(nameof(source))).Source;

    /// <summary>Shares a read-only Aion owner without exposing a mutable series.</summary>
    public static IReadOnlyNodaTimeSeries<T> AsNodaTimeSeries<T>(this IReadOnlyTimeSeries<T> source)
        where T : struct, INumber<T> => source switch
    {
        null => throw new ArgumentNullException(nameof(source)),
        IReadOnlyStepwiseTimeSeries<T> bounded => bounded.AsNodaTimeSeries(),
        ISeriesView<T> view => view.Data.AsNodaTimeSeries(),
        TimeSeries<T> series => new ReadOnlyNodaView<T>(series.AsNodaTimeSeries()),
        _ => throw new NotSupportedException("A live view requires Aion storage. Use ToNodaTimeSeries to copy.")
    };

    /// <summary>Shares a read-only Aion owner without exposing a mutable series.</summary>
    public static IReadOnlyTimeSeries<T> AsDateTimeOffsetSeries<T>(this IReadOnlyNodaTimeSeries<T> source)
        where T : struct, INumber<T> => source switch
    {
        null => throw new ArgumentNullException(nameof(source)),
        IReadOnlyNodaStepwiseTimeSeries<T> bounded => bounded.AsDateTimeOffsetSeries(),
        NodaTimeSeries<T> series => new ReadOnlyNativeView<T>(series.Source),
        ReadOnlyNodaView<T> view => new ReadOnlyNativeView<T>(view.Source.Source),
        _ => throw new NotSupportedException("A live view requires Aion storage. Use ToDateTimeOffsetSeries to copy.")
    };

    /// <summary>Copies observations, grid and calendar rules into an independent NodaTime series.</summary>
    public static NodaTimeSeries<T> ToNodaTimeSeries<T>(this IReadOnlyTimeSeries<T> source) where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source is ISeriesView<T> nativeView)
            return nativeView.Data.ToNodaTimeSeries();
        var owner = source switch
        {
            TimeSeries<T> series => series,
            IReadOnlyStepwiseTimeSeries<T> bounded => StepwiseSeriesInterop.TryGetStorage(bounded),
            _ => null
        };
        if (owner is not null)
            return new(owner.Snapshot());

        var zone = source.TimeZone ?? throw MissingRules();
        var calendar = source.CalendarId is null && source.CalendarVersion is null && ReferenceEquals(zone, TimeZoneInfo.Utc)
            ? null : new NativeCalendar(zone, source.CalendarVersion);
        return new(Copy(source.Granularity, source.AlignMode, source.Profile, source.CalendarId, calendar,
            source.GetUtcPoints()));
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
        if (owner is not null)
            return owner.Snapshot();

        var zone = source.TimeZone ?? throw MissingRules();
        var calendar = source.CalendarId is null && source.CalendarVersion is null && ReferenceEquals(zone, DateTimeZone.Utc)
            ? null : new NodaCalendar(zone, source.CalendarVersion);
        return Copy(source.Granularity, source.AlignMode, source.Profile, source.CalendarId, calendar,
            source.GetPoints().Select(point =>
                new TimeSeriesPoint<T>(InstantConversion.ToNative(point.Timestamp), point.Value)));
    }

    private static NotSupportedException MissingRules() =>
        new("A third-party calendar requires a typed zone matching the declared identifier.");

    private static TimeSeries<T> Copy<T>(Granularity granularity, AlignMode alignment, TimeSeriesProfile profile,
        string? calendarId, SeriesCalendar? calendar, IEnumerable<TimeSeriesPoint<T>> points)
        where T : struct, INumber<T>
    {
        if (calendarId is not null && calendarId != calendar?.Id)
            throw MissingRules();
        var copy = new TimeSeries<T>(granularity, profile, alignment, 0, calendar);
        DateTimeOffset? previous = null;
        foreach (var point in points)
        {
            // Set validates strict grids, including local calendar boundaries.
            // A truncating source must still enumerate its actual aligned keys.
            if (point.Timestamp <= previous ||
                (alignment == AlignMode.Truncate && !GranularityGrid.IsAligned(point.Timestamp, granularity)))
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
        public Granularity Granularity => Source.Granularity;
        public TimeSeriesProfile Profile => Source.Profile;
        public AlignMode AlignMode => Source.AlignMode;
        public string? CalendarId => Source.CalendarId;
        public string? CalendarVersion => Source.CalendarVersion;
        public int Count => Source.Count;
        public Instant MinDate => Source.MinDate;
        public Instant MaxDate => Source.MaxDate;
        public T this[Instant timestamp] => Source[timestamp];
        public bool TryGetValue(Instant timestamp, out T value) => Source.TryGetValue(timestamp, out value);
        public DateTimeZone? TimeZone => Source.TimeZone;
        public IEnumerable<NodaTimeSeriesPoint<T>> GetPoints() => Source.GetPoints();
        public IEnumerable<ZonedTimeSeriesPoint<T>> GetZonedPoints() => Source.GetZonedPoints();
        public IEnumerable<T> GetValues() => Source.GetValues();
    }

    private sealed class ReadOnlyNativeView<T>(TimeSeries<T> source) : IReadOnlyTimeSeries<T>, ISeriesView<T>
        where T : struct, INumber<T>
    {
        private TimeSeries<T> Source { get; } = source;
        IReadOnlyTimeSeries<T> ISeriesView<T>.Data => Source;
        public Granularity Granularity => Source.Granularity;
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
