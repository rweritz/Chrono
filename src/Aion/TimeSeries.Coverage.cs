namespace Aion;

public sealed partial class TimeSeries<T>
{
    /// <summary>True when the series is nonempty and every slot from MinDate through MaxDate is present.</summary>
    /// <exception cref="NotSupportedException">Irregular observations have no expected spacing.</exception>
    public bool IsContiguous
    {
        get
        {
            RequireRegularGrid();
            return Count != 0 && (UsesCalendarGrid
                ? !GetUtcGaps().Any()
                : LastKey - FirstKey == Count - 1L);
        }
    }

    /// <summary>Checks every slot in [startInclusive, endExclusive), using the same alignment as SetSegment.
    /// Missing observations outside the requested interval do not affect the result.</summary>
    /// <exception cref="NotSupportedException">Irregular observations have no expected spacing.</exception>
    /// <exception cref="ArgumentException">A boundary is invalid or the aligned interval is not positive.</exception>
    public bool HasCompleteCoverage(DateTimeOffset startInclusive, DateTimeOffset endExclusive) =>
        HasCompleteCoverageAtTicks(startInclusive.UtcTicks, endExclusive.UtcTicks);

    internal bool HasCompleteCoverageAtTicks(long startInclusive, long endExclusive)
    {
        RequireRegularGrid();
        var (start, end) = SegmentBounds(startInclusive, endExclusive);
        if (UsesCalendarGrid)
            return HasCalendarCoverage(start, end);

        if (end - start > Count)
            return false;
        if (IsContiguous)
            return start >= FirstKey && end <= LastKey + 1;

        // Only inspect presence bits, even when every observation has a different value.
        while (start < end)
        {
            long blockStart = start & ~63L;
            long next = Math.Min(blockStart + 64, end);
            ulong required = (ulong.MaxValue << (int)(start - blockStart)) & (ulong.MaxValue >> (int)(-next & 63));
            ulong present = _window?.ReadMask(blockStart) ?? _adaptive!.ReadMask(blockStart);
            if ((present & required) != required)
                return false;
            start = next;
        }
        return true;
    }

    private bool HasCalendarCoverage(long start, long end)
    {
        ValidateCalendarBoundary(start);
        ValidateCalendarBoundary(end);
        var keys = _sorted!.TickKeys;
        int index = keys.BinarySearch(start);
        if (index < 0)
            return false;

        // Advance by actual local boundaries, including across skipped dates.
        foreach (var boundary in Calendar!.Boundaries(new(start, TimeSpan.Zero), Granularity))
        {
            if (boundary.UtcTicks >= end)
                return true;
            if (index == keys.Length || keys[index++] != boundary.UtcTicks)
                return false;
        }
        return false;
    }

    /// <summary>Enumerates maximal half-open gaps between observations in order, using the series offsets.</summary>
    /// <exception cref="NotSupportedException">Irregular observations have no expected spacing.</exception>
    public IEnumerable<(DateTimeOffset StartInclusive, DateTimeOffset EndExclusive)> GetGaps() =>
        GetUtcGaps().Select(gap => (Project(gap.StartInclusive), Project(gap.EndExclusive)));

    internal IEnumerable<(DateTimeOffset StartInclusive, DateTimeOffset EndExclusive)> GetUtcGaps() =>
        GapsBetween(GetUtcRuns());

    private static IEnumerable<(DateTimeOffset, DateTimeOffset)> GapsBetween(IEnumerable<TimeSeriesRun<T>> runs)
    {
        DateTimeOffset? previousEnd = null;
        foreach (var run in runs)
        {
            if (previousEnd is { } start && start < run.StartInclusive)
                yield return (start, run.StartInclusive);
            previousEnd = run.EndExclusive;
        }
    }

    /// <summary>Enumerates the first observation of each constant run. A gap always starts a new run.</summary>
    /// <exception cref="NotSupportedException">Irregular observations have no expected spacing.</exception>
    public IEnumerable<TimeSeriesPoint<T>> GetChangePoints() =>
        GetUtcRuns().Select(run => new TimeSeriesPoint<T>(Project(run.StartInclusive), run.Value));

    private void RequireRegularGrid()
    {
        if (Granularity == Granularity.NonStandard)
            throw new NotSupportedException("Coverage requires a regular grid.");
    }
}
