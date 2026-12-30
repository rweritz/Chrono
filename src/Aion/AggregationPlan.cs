using System.Numerics;

namespace Aion;

/// <summary>Immutable calendar boundaries for one source grid and inclusive observation window.
/// Reusable across numeric types, profiles and gap patterns, including concurrent readers.</summary>
public sealed class AggregationPlan
{
    internal readonly record struct Bucket(long FirstKey, DateTimeOffset Start);

    private readonly SeriesCalendar? _sourceCalendar;
    private readonly Bucket[] _buckets;
    internal SeriesCalendar? Calendar { get; }
    internal ReadOnlySpan<Bucket> Buckets => _buckets;

    /// <summary>Required input granularity.</summary>
    public Granularity SourceGranularity { get; }
    /// <summary>Required input alignment.</summary>
    public AlignMode AlignMode { get; }
    /// <summary>First included observation in UTC, or null for an empty window.</summary>
    public DateTimeOffset? MinDate { get; }
    /// <summary>Last included observation in UTC, or null for an empty window.</summary>
    public DateTimeOffset? MaxDate { get; }
    /// <summary>Output granularity.</summary>
    public Granularity TargetGranularity { get; }
    /// <summary>Provider zone identifier, or null for the canonical UTC grid.</summary>
    public string? CalendarId => Calendar?.Id;
    /// <summary>Provider rule version when available.</summary>
    public string? CalendarVersion => Calendar?.Version;

    private AggregationPlan(Granularity source, AlignMode alignment, SeriesCalendar? sourceCalendar,
        DateTimeOffset? min, DateTimeOffset? max, Granularity target, SeriesCalendar? calendar)
    {
        if (target == Granularity.NonStandard || !Enum.IsDefined(target))
            throw new NotSupportedException("Aggregation requires a regular target granularity.");
        if (sourceCalendar is not null && calendar is not null && !sourceCalendar.SameRules(calendar))
            throw new InvalidOperationException("Reconcile calendar rules before changing calendars.");
        if (sourceCalendar is not null && source >= Granularity.HalfDay &&
            (target < source || (source == Granularity.Week && target != source)))
            throw new InvalidOperationException("The requested grid could split existing calendar buckets.");

        SourceGranularity = source;
        AlignMode = alignment;
        _sourceCalendar = sourceCalendar;
        MinDate = min;
        MaxDate = max;
        TargetGranularity = target;
        Calendar = calendar ?? sourceCalendar;

        if (Calendar is null || target <= Granularity.Hour || min is null)
        {
            // UTC grid geometry is implicit. Preserve the existing vectorized paths.
            _buckets = [];
            return;
        }

        bool ticks = source == Granularity.NonStandard || (sourceCalendar is not null && source >= Granularity.HalfDay);
        var grid = ticks ? default : new PeriodGeometry.SlotGrid(source, AlignMode.Truncate);
        var buckets = new List<Bucket>();
        foreach (var boundary in Calendar.Boundaries(min.Value, target))
        {
            if (boundary > max)
                break;
            // A rollback just after midnight can return the wall clock to the
            // previous date. The last boundary at or before min starts the window.
            if (boundary <= min)
                buckets.Clear();
            long key = boundary.UtcTicks;
            if (!ticks)
            {
                key = grid.ToSlot(boundary);
                if (PeriodGeometry.FromSlot(key, source) < boundary)
                    key++; // First slot on or after a fractional offset boundary.
            }
            buckets.Add(new(key, boundary));
        }
        _buckets = buckets.ToArray();
    }

    internal static AggregationPlan Create<T>(TimeSeries<T> source, Granularity targetGranularity, SeriesCalendar? calendar)
        where T : struct, INumber<T>
    {
        RequireCompatibleRollup(source, calendar);
        return new(source.Granularity, source.AlignMode, source.Calendar,
            source.Count == 0 ? null : new(source.MinUtcTicks, TimeSpan.Zero),
            source.Count == 0 ? null : new(source.MaxUtcTicks, TimeSpan.Zero), targetGranularity, calendar);
    }

    private static void RequireCompatibleRollup<T>(TimeSeries<T> source, SeriesCalendar? calendar)
        where T : struct, INumber<T>
    {
        if (source.IsUtcRollup && calendar is { IsUtc: false })
            throw new InvalidOperationException("Reaggregate the original observations to change UTC calendar buckets.");
    }

    internal void Validate<T>(TimeSeries<T> source) where T : struct, INumber<T>
    {
        RequireCompatibleRollup(source, Calendar);
        if (SourceGranularity != source.Granularity || AlignMode != source.AlignMode ||
            !SeriesCalendar.Compatible(_sourceCalendar, source.Calendar) ||
            (source.Count == 0 ? MinDate.HasValue
                : MinDate?.UtcTicks != source.MinUtcTicks || MaxDate?.UtcTicks != source.MaxUtcTicks))
            throw new InvalidOperationException("Source grid, calendar or observation window does not match the plan.");
    }
}
