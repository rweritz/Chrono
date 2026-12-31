using System.Numerics;

namespace Aion;

public sealed partial class TimeSeries<T>
{
    // A raw daily observation is a point. A daily UTC total already combines
    // an interval and cannot be reassigned to another zone by its start alone.
    internal bool IsUtcRollup { get; private set; }
    internal SeriesCalendar? Calendar { get; private set; }

    private bool UsesCalendarGrid => Granularity >= Granularity.HalfDay && Calendar is not null;

    private void ValidateCalendarBoundary(long utcTicks)
    {
        if (UsesCalendarGrid)
            Calendar!.Validate(new(utcTicks, TimeSpan.Zero), Granularity);
    }

    /// <inheritdoc/>
    public TimeZoneInfo? TimeZone => Calendar is null ? TimeZoneInfo.Utc : (Calendar as NativeCalendar)?.Zone;

    internal DateTimeOffset Project(DateTimeOffset utc) => Calendar?.Project(utc) ?? utc;

    /// <summary>Series time zone identifier. UTC and equivalent zones use "UTC".</summary>
    public string CalendarId => Calendar?.Id ?? "UTC";
    /// <summary>Retained calendar rule version when available.</summary>
    public string? CalendarVersion => Calendar?.Version;

    // Local calendar slots are indexed by their actual UTC starts. A fixed
    // duration cannot represent 23/25-hour days or wholly skipped dates.
    private TimeSeries(Granularity granularity, TimeSeriesProfile profile, SortedArrayStorage<T> sorted,
        SeriesCalendar? calendar)
    {
        Profile = profile;
        _sorted = sorted;
        Calendar = calendar;
        if (granularity != Granularity.NonStandard)
            _grid = new(granularity);
    }

    private TimeSeries(TimeSeries<T> source)
    {
        Profile = source.Profile;
        Calendar = source.Calendar;
        IsUtcRollup = source.IsUtcRollup;
        _grid = source._grid;
        _sorted = source._sorted?.Copy();
        _window = source._window?.Copy();
        _adaptive = source._adaptive?.Copy();
    }

    internal TimeSeries<T> Snapshot() => new(this);

    internal static TimeSeries<T> RestoreWithCalendar(Granularity granularity, TimeSeriesProfile profile,
        SeriesCalendar? calendar, bool isUtcRollup) =>
        new(granularity, profile, 0, calendar) { IsUtcRollup = isUtcRollup };

    private DateTimeOffset? NextBoundary(DateTimeOffset aligned)
    {
        foreach (var next in Calendar!.Boundaries(aligned, Granularity))
            if (next > aligned)
                return next;
        return null;
    }

    private void SetCalendarSegment(DateTimeOffset start, DateTimeOffset end, T value)
    {
        Calendar!.Validate(start, Granularity);
        Calendar.Validate(end, Granularity);
        foreach (var at in Calendar.Boundaries(start, Granularity))
        {
            if (at >= end)
                break;
            _sorted!.Set(at, value);
        }
    }

    private IEnumerable<TimeSeriesRun<T>> CalendarRuns()
    {
        DateTimeOffset? start = null, end = null;
        T current = default;
        foreach (var point in _sorted!.GetPoints())
        {
            if (point.Timestamp != end || !AdaptiveBlock<T>.SameValue(current, point.Value))
            {
                if (start.HasValue)
                    yield return new(start.Value, end, current);
                start = point.Timestamp;
                current = point.Value;
            }
            end = NextBoundary(point.Timestamp);
        }
        if (start.HasValue)
            yield return new(start.Value, end, current);
    }

    internal TimeSeries<TOut> Execute<TOut, TAggregator>(AggregationPlan plan, TAggregator aggregator)
        where TOut : struct, INumber<TOut>
        where TAggregator : struct, IAggregator<T, TOut>
    {
        ArgumentNullException.ThrowIfNull(plan);
        plan.Validate(this);
        if (plan.Calendar is null || plan.TargetGranularity <= Granularity.Hour)
        {
            var elapsed = AggregateUtc<TOut, TAggregator>(plan.TargetGranularity, aggregator);
            elapsed.Calendar = plan.Calendar;
            return elapsed;
        }

        var buckets = plan.Buckets;
        var output = new SortedArrayStorage<TOut>(Math.Min(buckets.Length, Count));
        int index = 0, count = 0;
        if (_sorted is not null)
        {
            var keys = _sorted.TickKeys;
            var values = _sorted.Values;
            for (int i = 0; i < keys.Length; i++)
                Add(keys[i], values[i]);
        }
        else
        {
            foreach (var (slot, value) in _window?.GetPoints() ?? _adaptive!.GetPoints())
                Add(slot, value);
        }

        if (count != 0)
            output.Set(buckets[index].Start, aggregator.Complete(count));
        return new(plan.TargetGranularity, Granularity == Granularity.NonStandard ? TimeSeriesProfile.Balanced : Profile,
            output, plan.Calendar);

        // Only numeric keys enter the loop. Each input supplies its own presence
        // mask / sorted keys, so a plan never captures offsets into an input.
        void Add(long key, T value)
        {
            var ranges = plan.Buckets;
            if (index + 1 < ranges.Length && key >= ranges[index + 1].FirstKey)
            {
                if (count != 0)
                    output.Set(ranges[index].Start, aggregator.Complete(count));
                count = 0;
                do index++;
                while (index + 1 < ranges.Length && key >= ranges[index + 1].FirstKey);
            }
            if (count == 0)
                aggregator.Reset();
            aggregator.Add(value);
            count++;
        }
    }
}
