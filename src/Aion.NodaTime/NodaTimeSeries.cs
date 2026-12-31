using System.Collections;
using System.Numerics;
using System.Runtime.CompilerServices;
using NodaTime;
using static Aion.NodaTime.InstantConversion;

namespace Aion.NodaTime;

/// <summary>Numeric observations at absolute instants with 100-nanosecond precision.</summary>
public sealed class NodaTimeSeries<T> : IReadOnlyNodaTimeSeries<T>, IEnumerable<NodaTimeSeriesPoint<T>>
    where T : struct, INumber<T>
{
    internal NodaTimeSeries(TimeSeries<T> source) => Source = source;

    internal TimeSeries<T> Source { get; }

    /// <summary>Creates a series with strict alignment. NonStandard selects irregular storage.</summary>
    public static NodaTimeSeries<T> Create(Granularity granularity, TimeSeriesProfile profile = TimeSeriesProfile.Performance,
        int capacity = 0) => new(TimeSeries<T>.Create(granularity, profile, capacity));

    /// <summary>Uses elapsed UTC slots through the hour and strict local boundaries from half-days onward.
    /// A null zone or a zone with UTC rules uses the canonical UTC grid.</summary>
    [System.Runtime.CompilerServices.OverloadResolutionPriority(-1)]
    public static NodaTimeSeries<T> Create(Granularity granularity, TimeSeriesProfile profile = TimeSeriesProfile.Performance,
        int capacity = 0, DateTimeZone? timeZone = null) =>
        new(new TimeSeries<T>(granularity, profile, capacity, NodaCalendar.For(timeZone)));

    /// <summary>Creates an empty series using the supplied profile and capacity hint.</summary>
    public static NodaTimeSeries<T> Create(Granularity granularity, TimeSeriesOptions options) =>
        new(TimeSeries<T>.Create(granularity, options));

    /// <summary>Creates a series with the supplied zone and options. Local calendar grids require strict alignment.</summary>
    [System.Runtime.CompilerServices.OverloadResolutionPriority(-1)]
    public static NodaTimeSeries<T> Create(Granularity granularity, TimeSeriesOptions options, DateTimeZone? timeZone) =>
        new(TimeSeries<T>.CreateWithCalendar(granularity, options, NodaCalendar.For(timeZone)));

    /// <summary>Creates a series of exact instants without grid alignment.</summary>
    public static NodaTimeSeries<T> CreateIrregular(int capacity = 0) => new(TimeSeries<T>.CreateIrregular(capacity));

    /// <summary>Stores exact instants and uses the selected zone for zoned points and aggregation.</summary>
    [System.Runtime.CompilerServices.OverloadResolutionPriority(-1)]
    public static NodaTimeSeries<T> CreateIrregular(int capacity = 0, DateTimeZone? timeZone = null) =>
        Create(Granularity.NonStandard, capacity: capacity, timeZone: timeZone);

    /// <inheritdoc/>
    public Granularity Granularity => Source.Granularity;
    /// <inheritdoc/>
    public TimeSeriesProfile Profile => Source.Profile;
    /// <inheritdoc/>
    public DateTimeZone? TimeZone => NodaCalendar.ZoneFor(Source.Calendar);
    /// <inheritdoc/>
    public string CalendarId => Source.CalendarId;
    /// <inheritdoc/>
    public string? CalendarVersion => Source.CalendarVersion;
    /// <inheritdoc/>
    public int Count => Source.Count;
    /// <inheritdoc/>
    public Instant MinDate => FromUtcTicks(Source.MinUtcTicks);
    /// <inheritdoc/>
    public Instant MaxDate => FromUtcTicks(Source.MaxUtcTicks);

    /// <inheritdoc/>
    public T this[Instant timestamp]
    {
        get => Source.GetAtTicks(ToUtcTicks(timestamp));
        set => Set(timestamp, value);
    }

    /// <inheritdoc/>
    public bool TryGetValue(Instant timestamp, out T value) => Source.TryGetAtTicks(ToUtcTicks(timestamp), out value);

    /// <summary>Inserts or replaces one observation.</summary>
    public void Set(Instant timestamp, T value) => Source.SetAtTicks(ToUtcTicks(timestamp), value);

    /// <summary>Assigns every grid slot in the half-open interval.</summary>
    public void SetSegment(Instant startInclusive, Instant endExclusive, T value) =>
        Source.SetSegmentAtTicks(ToUtcTicks(startInclusive), ToUtcTicks(endExclusive), value);

    /// <summary>Deletes an observation and returns whether it existed.</summary>
    public bool Remove(Instant timestamp) => Source.RemoveAtTicks(ToUtcTicks(timestamp));

    /// <summary>Deletes observations in the half-open interval.</summary>
    public void RemoveSegment(Instant startInclusive, Instant endExclusive) =>
        Source.RemoveSegmentAtTicks(ToUtcTicks(startInclusive), ToUtcTicks(endExclusive));

    /// <summary>Removes all observations, leaving the series ready for reuse.</summary>
    public void Clear() => Source.Clear();

    /// <summary>Repacks adaptive blocks or trims unused irregular capacity.</summary>
    public void Optimize() => Source.Optimize();

    /// <summary>Reports storage utilization without changing observations.</summary>
    public TimeSeriesStatistics GetStatistics() => Source.GetStatistics();

    /// <inheritdoc/>
    public IEnumerable<NodaTimeSeriesPoint<T>> GetPoints() => GetPoints(Source);

    /// <inheritdoc/>
    public IEnumerable<T> GetValues() => Source.GetValues();

    /// <inheritdoc/>
    public IEnumerable<ZonedTimeSeriesPoint<T>> GetZonedPoints() => GetZonedPoints(Source);

    internal static IEnumerable<ZonedTimeSeriesPoint<T>> GetZonedPoints(TimeSeries<T> source) =>
        NodaCalendar.ZoneFor(source.Calendar) is { } zone
            ? source.ProjectPoints<ZonedTimeSeriesPoint<T>, ZonedProjection>(new(zone))
            : source.ProjectPoints<ZonedTimeSeriesPoint<T>, NativeProjection>(new(source.Calendar!));

    private readonly struct ZonedProjection(DateTimeZone zone)
        : TimeSeries<T>.IPointProjection<ZonedTimeSeriesPoint<T>>
    {
        // ZonedDateTime validates even an explicitly supplied offset against
        // the original zone. Let the constructor perform the only lookup.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ZonedTimeSeriesPoint<T> Project(long ticks, T value) =>
            new(new ZonedDateTime(FromUtcTicks(ticks), zone), value);
    }

    private struct NativeProjection(SeriesCalendar calendar)
        : TimeSeries<T>.IPointProjection<ZonedTimeSeriesPoint<T>>
    {
        // BclDateTimeZone can disagree with TimeZoneInfo at transitions.
        private SeriesCalendar.OffsetReader _offsets = new(calendar);
        private DateTimeZone _fixedZone = DateTimeZone.Utc;

        public ZonedTimeSeriesPoint<T> Project(long ticks, T value)
        {
            var offset = Offset.FromTimeSpan(_offsets.Read(ticks));
            if (_fixedZone.MinOffset != offset)
                _fixedZone = DateTimeZone.ForOffset(offset);
            return new(FromUtcTicks(ticks).InZone(_fixedZone), value);
        }
    }

    internal static IEnumerable<NodaTimeSeriesPoint<T>> GetPoints(TimeSeries<T> source) =>
        source.ProjectPoints<NodaTimeSeriesPoint<T>, InstantProjection>(default);

    private readonly struct InstantProjection : TimeSeries<T>.IPointProjection<NodaTimeSeriesPoint<T>>
    {
        public NodaTimeSeriesPoint<T> Project(long ticks, T value) => new(FromUtcTicks(ticks), value);
    }

    /// <summary>True for nonempty regular coverage with no missing slots between the first and last observations.</summary>
    /// <exception cref="NotSupportedException">Irregular observations have no expected spacing.</exception>
    public bool IsContiguous => Source.IsContiguous;

    /// <summary>Checks every slot in the positive half-open interval using the alignment of SetSegment.</summary>
    /// <exception cref="NotSupportedException">Irregular observations have no expected spacing.</exception>
    public bool HasCompleteCoverage(Instant startInclusive, Instant endExclusive) =>
        Source.HasCompleteCoverageAtTicks(ToUtcTicks(startInclusive), ToUtcTicks(endExclusive));

    /// <summary>Enumerates maximal half-open gaps between observations in instant order.</summary>
    /// <exception cref="NotSupportedException">Irregular observations have no expected spacing.</exception>
    public IEnumerable<(Instant StartInclusive, Instant EndExclusive)> GetGaps() =>
        Source.GetUtcGaps().Select(gap => (ToInstant(gap.StartInclusive), ToInstant(gap.EndExclusive)));

    /// <summary>Enumerates the first observation of each constant run, including after a gap.</summary>
    /// <exception cref="NotSupportedException">Irregular observations have no expected spacing.</exception>
    public IEnumerable<NodaTimeSeriesPoint<T>> GetChangePoints() =>
        Source.GetUtcRuns().Select(run => new NodaTimeSeriesPoint<T>(ToInstant(run.StartInclusive), run.Value));

    /// <summary>Enumerates maximal constant runs on a regular grid, ending at each gap.</summary>
    public IEnumerable<NodaTimeSeriesRun<T>> GetRuns() => ConvertRuns(Source.GetUtcRuns());

    private static IEnumerable<NodaTimeSeriesRun<T>> ConvertRuns(IEnumerable<TimeSeriesRun<T>> runs)
    {
        foreach (var run in runs)
            yield return new(ToInstant(run.StartInclusive), run.EndExclusive is { } end ? ToInstant(end) : null, run.Value);
    }

    /// <summary>Enumerates observations in ascending order.</summary>
    public IEnumerator<NodaTimeSeriesPoint<T>> GetEnumerator() => GetPoints().GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Adds corresponding values on the intersection of the two series.</summary>
    public static NodaTimeSeries<T> operator +(NodaTimeSeries<T> left, NodaTimeSeries<T> right) =>
        NodaTimeSeriesMath.Add(left, right);

    /// <summary>Adds a scalar to each observation, preserving gaps.</summary>
    public static NodaTimeSeries<T> operator +(NodaTimeSeries<T> source, T scalar) =>
        NodaTimeSeriesMath.Add(source, scalar);

    /// <summary>Subtracts corresponding values on the intersection of the two series.</summary>
    public static NodaTimeSeries<T> operator -(NodaTimeSeries<T> left, NodaTimeSeries<T> right) =>
        NodaTimeSeriesMath.Subtract(left, right);

    /// <summary>Subtracts a scalar from each observation, preserving gaps.</summary>
    public static NodaTimeSeries<T> operator -(NodaTimeSeries<T> source, T scalar) =>
        NodaTimeSeriesMath.Subtract(source, scalar);

    /// <summary>Multiplies corresponding values on the intersection of the two series.</summary>
    public static NodaTimeSeries<T> operator *(NodaTimeSeries<T> left, NodaTimeSeries<T> right) =>
        NodaTimeSeriesMath.Multiply(left, right);

    /// <summary>Multiplies each observation by a scalar, preserving gaps.</summary>
    public static NodaTimeSeries<T> operator *(NodaTimeSeries<T> source, T scalar) =>
        NodaTimeSeriesMath.Multiply(source, scalar);

    /// <summary>Divides corresponding values on the intersection of the two series.</summary>
    public static NodaTimeSeries<T> operator /(NodaTimeSeries<T> left, NodaTimeSeries<T> right) =>
        NodaTimeSeriesMath.Divide(left, right);

    /// <summary>Divides each observation by a scalar, preserving gaps.</summary>
    public static NodaTimeSeries<T> operator /(NodaTimeSeries<T> source, T scalar) =>
        NodaTimeSeriesMath.Divide(source, scalar);
}
