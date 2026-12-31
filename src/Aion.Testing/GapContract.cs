using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Aion.Testing;

// Expected slots are UTC ticks. Through the hour they advance on elapsed UTC
// time; from half-days onward a retained calendar resolves the actual local
// boundaries (ADR 0004). Irregular series have no slots of their own.
internal sealed class SlotGeometry
{
    private static readonly long _maxTicks = DateTimeOffset.MaxValue.UtcTicks;
    private readonly SeriesCalendar? _calendar;
    private readonly bool _rulesAvailable;

    private SlotGeometry(Granularity granularity, SeriesCalendar? calendar, string calendarName, bool rulesAvailable)
    {
        Granularity = granularity;
        _calendar = calendar;
        CalendarName = calendarName;
        _rulesAvailable = rulesAvailable;
    }

    internal Granularity Granularity { get; }
    internal string CalendarName { get; }
    private bool UsesCalendar => _calendar is not null && Granularity >= Granularity.HalfDay;

    // A projection may name a calendar without exposing its rules. Elapsed
    // grids do not need them; local calendar grids cannot be derived.
    internal static SlotGeometry For(Granularity granularity, SeriesCalendar? calendar, string? calendarId, bool rulesAvailable) =>
        new(granularity, calendar, calendar?.Id ?? calendarId ?? "UTC", rulesAvailable || granularity < Granularity.HalfDay);

    internal bool SameSlots(SlotGeometry other) =>
        Granularity == other.Granularity &&
        (Granularity < Granularity.HalfDay || SeriesCalendar.Compatible(_calendar, other._calendar));

    internal void RequireRegular()
    {
        if (Granularity == Granularity.NonStandard)
            throw new NotSupportedException("Irregular series require an explicit expected grid.");
        RequireRules();
    }

    private void RequireRules()
    {
        if (!_rulesAvailable)
            throw new NotSupportedException($"Calendar rules for {CalendarName} are unavailable for {Granularity} slots.");
    }

    internal void ValidateAligned(long ticks, Func<long, string> format, string parameterName)
    {
        if (Granularity == Granularity.NonStandard)
            return;
        RequireRules();
        var timestamp = new DateTimeOffset(ticks, TimeSpan.Zero);
        bool aligned;
        if (UsesCalendar)
        {
            try
            {
                _calendar!.Validate(timestamp, Granularity);
                aligned = true;
            }
            catch (ArgumentException)
            {
                aligned = false;
            }
        }
        else
        {
            aligned = PeriodGeometry.IsAligned(timestamp, Granularity);
        }

        if (!aligned)
            throw new ArgumentException($"{format(ticks)} is not a {Granularity} boundary in {CalendarName}.", parameterName);
    }

    // Stops at the last representable slot instead of computing its successor.
    internal IEnumerable<long> SlotsFrom(long start)
    {
        if (UsesCalendar)
        {
            foreach (var boundary in _calendar!.Boundaries(new(start, TimeSpan.Zero), Granularity))
                yield return boundary.UtcTicks;
            yield break;
        }

        if (PeriodGeometry.TryGetFixedTicks(Granularity, out var step))
        {
            for (var ticks = start; ; ticks += step)
            {
                yield return ticks;
                if (ticks > _maxTicks - step)
                    yield break;
            }
        }

        var grid = new PeriodGeometry.SlotGrid(Granularity);
        for (var slot = grid.ToSlot(start); ; slot++)
        {
            long ticks;
            try
            {
                ticks = grid.UtcTicksFromSlot(slot);
            }
            catch (ArgumentOutOfRangeException)
            {
                yield break;
            }
            catch (OverflowException)
            {
                yield break;
            }

            yield return ticks;
        }
    }
}

/// <summary>Presence of a series on UTC ticks, independent of its timestamp API.</summary>
internal sealed class GapSubject(
    SlotGeometry geometry,
    Func<int> count,
    Func<long> first,
    Func<long> last,
    Func<IEnumerable<long>> present,
    Func<long, string> format)
{
    internal SlotGeometry Geometry { get; } = geometry;
    internal int Count => count();
    internal long First => first();
    internal long Last => last();
    internal IEnumerable<long> Present() => present();
    internal string Format(long ticks) => format(ticks);
}

internal static class GapContract
{
    private readonly record struct Gap(long First, long Last, long? End);

    // A gap is a maximal run of consecutive absent expected slots.
    private sealed class Tally
    {
        private long? _start;
        private long _last;

        internal long Expected { get; private set; }
        internal long Present { get; private set; }
        internal long Missing { get; private set; }
        internal long Gaps { get; private set; }
        internal long? FirstPresent { get; private set; }
        internal Gap? FirstGap { get; private set; }

        internal void Add(long slot, bool present)
        {
            Expected++;
            if (present)
            {
                Present++;
                FirstPresent ??= slot;
                Close(slot);
                return;
            }

            Missing++;
            if (_start is null)
            {
                _start = slot;
                Gaps++;
            }
            _last = slot;
        }

        internal void Close(long? end)
        {
            if (_start is { } start)
                FirstGap ??= new(start, _last, end);
            _start = null;
        }
    }

    private sealed class Cursor(IEnumerable<long> present) : IDisposable
    {
        private readonly IEnumerator<long> _points = present.GetEnumerator();
        private bool _started, _has;

        internal bool Contains(long slot)
        {
            if (!_started)
            {
                _started = true;
                _has = _points.MoveNext();
            }
            while (_has && _points.Current < slot)
                _has = _points.MoveNext();
            return _has && _points.Current == slot;
        }

        public void Dispose() => _points.Dispose();
    }

    private sealed record Window(IEnumerable<long> Slots, long? EndExclusive, long? LastInclusive, string Text);

    internal static void HasNoGaps(GapSubject subject)
    {
        subject.Geometry.RequireRegular();
        var (tally, window) = Internal(subject);
        if (tally.Gaps != 0)
            Fail(subject, $"Time series gap detected over {window}. Expected 0 gaps. Actual {tally.Gaps}; {Summary(tally)}.{FirstGap(subject, tally)}");
    }

    internal static void HasGaps(GapSubject subject)
    {
        subject.Geometry.RequireRegular();
        var (tally, window) = Internal(subject);
        if (tally.Gaps == 0)
            Fail(subject, $"Time series has no gaps over {window}. Expected at least one gap. Actual 0; {Summary(tally)}.");
    }

    internal static void HasGapCount(GapSubject subject, int expectedCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(expectedCount);
        subject.Geometry.RequireRegular();
        var (tally, window) = Internal(subject);
        CheckGapCount(subject, tally, window, expectedCount);
    }

    internal static void HasGapCount(GapSubject subject, IEnumerable<long> expectedGrid, int expectedCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(expectedCount);
        var (tally, window) = Explicit(subject, expectedGrid);
        CheckGapCount(subject, tally, window, expectedCount);
    }

    internal static void HasMissingObservationCount(GapSubject subject, int expectedCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(expectedCount);
        subject.Geometry.RequireRegular();
        var (tally, window) = Internal(subject);
        CheckMissingCount(subject, tally, window, expectedCount);
    }

    internal static void HasMissingObservationCount(GapSubject subject, IEnumerable<long> expectedGrid, int expectedCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(expectedCount);
        var (tally, window) = Explicit(subject, expectedGrid);
        CheckMissingCount(subject, tally, window, expectedCount);
    }

    internal static void HasGapBetween(GapSubject subject, long startInclusive, long endExclusive)
    {
        var window = Range(subject, startInclusive, endExclusive);
        var tally = Scan(subject, window);
        if (tally.FirstPresent is { } present)
            Fail(subject, $"Time series has a present observation at {subject.Format(present)} in requested gap {window.Text}. Expected {tally.Expected} missing slots. Actual {tally.Missing}.");
    }

    internal static void IsCompleteBetween(GapSubject subject, long startInclusive, long endExclusive)
    {
        var window = Range(subject, startInclusive, endExclusive);
        CheckComplete(subject, Scan(subject, window), window.Text);
    }

    internal static void IsComplete(GapSubject subject, IEnumerable<long> expectedGrid)
    {
        var (tally, window) = Explicit(subject, expectedGrid);
        CheckComplete(subject, tally, window);
    }

    internal static void HasSameGapsAs(GapSubject expected, GapSubject actual, long startInclusive, long endExclusive)
    {
        var window = Range(expected, startInclusive, endExclusive);
        if (!expected.Geometry.SameSlots(actual.Geometry))
            Fail(actual, $"Time series grid mismatch. Expected {expected.Geometry.Granularity} (Calendar {expected.Geometry.CalendarName}). Actual {actual.Geometry.Granularity}.");
        Range(actual, startInclusive, endExclusive);
        ComparePatterns(expected, actual, window);
    }

    internal static void HasSameGapsAs(GapSubject expected, GapSubject actual, IEnumerable<long> expectedGrid)
    {
        var grid = Grid(expectedGrid);
        Align(expected, grid);
        Align(actual, grid);
        ComparePatterns(expected, actual, new(grid, null, null, ExplicitText(actual, grid)));
    }

    private static void ComparePatterns(GapSubject expected, GapSubject actual, Window window)
    {
        Tally left = new(), right = new();
        long? conflict = null;
        var expectedPresentAtConflict = false;
        using (var expectedCursor = new Cursor(expected.Present()))
        using (var actualCursor = new Cursor(actual.Present()))
        {
            foreach (var slot in Bounded(window))
            {
                var inExpected = expectedCursor.Contains(slot);
                var inActual = actualCursor.Contains(slot);
                left.Add(slot, inExpected);
                right.Add(slot, inActual);
                if (conflict is null && inExpected != inActual)
                {
                    conflict = slot;
                    expectedPresentAtConflict = inExpected;
                }
            }
        }

        if (conflict is { } at)
        {
            var expectedState = expectedPresentAtConflict ? "present" : "absent";
            var actualState = expectedPresentAtConflict ? "absent" : "present";
            Fail(actual, $"Time series gap pattern mismatch over {window.Text}; first conflict at {actual.Format(at)}. Expected {expectedState}. Actual {actualState}. Expected {Summary(left)}. Actual {Summary(right)}.");
        }
    }

    private static void CheckGapCount(GapSubject subject, Tally tally, string window, int expectedCount)
    {
        if (tally.Gaps != expectedCount)
            Fail(subject, $"Time series gap count mismatch over {window}. Expected {expectedCount}. Actual {tally.Gaps}; {Summary(tally)}.{FirstGap(subject, tally)}");
    }

    private static void CheckMissingCount(GapSubject subject, Tally tally, string window, int expectedCount)
    {
        if (tally.Missing != expectedCount)
            Fail(subject, $"Time series missing observation count mismatch over {window}. Expected {expectedCount}. Actual {tally.Missing}; {Summary(tally)}.{FirstGap(subject, tally)}");
    }

    private static void CheckComplete(GapSubject subject, Tally tally, string window)
    {
        if (tally.Missing != 0)
            Fail(subject, $"Time series is incomplete over {window}. Expected {tally.Expected} present slots. Actual {tally.Present}; {Summary(tally)}.{FirstGap(subject, tally)}");
    }

    // Internal coverage spans the first through the last present observation.
    private static (Tally Tally, string Window) Internal(GapSubject subject)
    {
        if (subject.Count == 0)
            return (new Tally(), "an empty series");

        var first = subject.First;
        var last = subject.Last;
        var window = new Window(subject.Geometry.SlotsFrom(first), null, last,
            $"[{subject.Format(first)}, {subject.Format(last)}]");
        return (Scan(subject, window), window.Text);
    }

    private static (Tally Tally, string Window) Explicit(GapSubject subject, IEnumerable<long> expectedGrid)
    {
        var grid = Grid(expectedGrid);
        Align(subject, grid);
        var window = new Window(grid, null, null, ExplicitText(subject, grid));
        return (Scan(subject, window), window.Text);
    }

    private static Window Range(GapSubject subject, long startInclusive, long endExclusive)
    {
        if (endExclusive <= startInclusive)
            throw new ArgumentException("The window must be nonempty and end after its start.", nameof(endExclusive));
        subject.Geometry.RequireRegular();
        subject.Geometry.ValidateAligned(startInclusive, subject.Format, nameof(startInclusive));
        subject.Geometry.ValidateAligned(endExclusive, subject.Format, nameof(endExclusive));
        return new(subject.Geometry.SlotsFrom(startInclusive), endExclusive, null,
            $"[{subject.Format(startInclusive)}, {subject.Format(endExclusive)})");
    }

    private static long[] Grid(IEnumerable<long> expectedGrid)
    {
        var grid = expectedGrid.ToArray();
        if (grid.Length == 0)
            throw new ArgumentException("The expected grid must not be empty.", "expectedTimestamps");
        for (var i = 1; i < grid.Length; i++)
        {
            if (grid[i] <= grid[i - 1])
                throw new ArgumentException("Expected timestamps must be strictly increasing.", "expectedTimestamps");
        }
        return grid;
    }

    private static void Align(GapSubject subject, long[] grid)
    {
        foreach (var ticks in grid)
            subject.Geometry.ValidateAligned(ticks, subject.Format, "expectedTimestamps");
    }

    private static string ExplicitText(GapSubject subject, long[] grid) =>
        $"expected grid [{subject.Format(grid[0])}, {subject.Format(grid[^1])}]";

    private static Tally Scan(GapSubject subject, Window window)
    {
        var tally = new Tally();
        using var cursor = new Cursor(subject.Present());
        foreach (var slot in Bounded(window))
            tally.Add(slot, cursor.Contains(slot));
        tally.Close(window.EndExclusive);
        return tally;
    }

    private static IEnumerable<long> Bounded(Window window)
    {
        foreach (var slot in window.Slots)
        {
            if (slot >= window.EndExclusive || slot > window.LastInclusive)
                yield break;
            yield return slot;
        }
    }

    private static string Summary(Tally tally) =>
        string.Create(CultureInfo.InvariantCulture, $"missing {tally.Missing} of {tally.Expected} slots in {tally.Gaps} gap(s)");

    // A trailing gap of an explicit grid has no known successor, so its last slot is inclusive.
    private static string FirstGap(GapSubject subject, Tally tally) => tally.FirstGap is { } gap
        ? gap.End is { } end
            ? $" First missing interval [{subject.Format(gap.First)}, {subject.Format(end)})."
            : $" First missing interval [{subject.Format(gap.First)}, {subject.Format(gap.Last)}]."
        : "";

    [DoesNotReturn]
    private static void Fail(GapSubject subject, string message) =>
        throw new TimeSeriesAssertionException($"{message} Calendar {subject.Geometry.CalendarName}.");
}
