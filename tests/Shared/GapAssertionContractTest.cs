using System.Numerics;
using Aion.Assertions;
using FluentAssertions;
using FluentAssertions.Execution;
#if NODATIME
using Aion.NodaTime;
using Aion.NodaTime.Assertions;
using NodaTime;
using SeriesAssert = Aion.NodaTime.Assertions.NodaTimeSeriesAssert;
using Stamp = NodaTime.Instant;
using Zone = NodaTime.DateTimeZone;
#else
using SeriesAssert = Aion.Assertions.TimeSeriesAssert;
using Stamp = System.DateTimeOffset;
using Zone = System.TimeZoneInfo;
#endif

namespace Aion.Contracts;

// Expected instants and slot counts are written out independently of the
// grid stepping under test. Diagnostics show local offsets natively and UTC for NodaTime.
public sealed class GapAssertionContractTest
{
#if NODATIME
    private static NodaTimeSeries<T> Create<T>(Granularity granularity, TimeSeriesProfile profile = TimeSeriesProfile.Performance,
        Zone? zone = null) where T : struct, INumber<T> =>
        NodaTimeSeries<T>.Create(granularity, profile, timeZone: zone);
    private static NodaTimeSeries<T> CreateIrregular<T>() where T : struct, INumber<T> => NodaTimeSeries<T>.CreateIrregular();
    private static Stamp At(DateTimeOffset utc) => Instant.FromDateTimeOffset(utc);
    private static Zone Find(string id) => DateTimeZoneProviders.Tzdb[id];
    private static string Show(DateTimeOffset utc, TimeSpan localOffset = default) =>
        utc.UtcDateTime.ToString("yyyy'-'MM'-'dd'T'HH':'mm':'ss'Z'", System.Globalization.CultureInfo.InvariantCulture);
#else
    private static TimeSeries<T> Create<T>(Granularity granularity, TimeSeriesProfile profile = TimeSeriesProfile.Performance,
        Zone? zone = null) where T : struct, INumber<T> =>
        TimeSeries<T>.Create(granularity, profile, timeZone: zone);
    private static TimeSeries<T> CreateIrregular<T>() where T : struct, INumber<T> => TimeSeries<T>.CreateIrregular();
    private static Stamp At(DateTimeOffset utc) => utc;
    private static Zone Find(string id) => TimeZoneInfo.FindSystemTimeZoneById(id);
    private static string Show(DateTimeOffset utc, TimeSpan localOffset = default) =>
        utc.ToOffset(localOffset).ToString("O", System.Globalization.CultureInfo.InvariantCulture);
#endif

    private static readonly DateTimeOffset Origin = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);
    private static Stamp H(int hour) => At(Origin.AddHours(hour));
    private static string ShowH(int hour) => Show(Origin.AddHours(hour));

    [Fact]
    public void FluentGapChecksSeparateRunsFromSlotsAndPropagateEnumerationErrors()
    {
        var series = Create<int>(Granularity.Hour);
        series[H(0)] = 0;
        series[H(3)] = 3;
        Stamp[] grid = [H(0), H(1), H(2), H(3)];
        var view = new ReadOnly<int>(series);
        view.Should().HaveGaps().And.HaveGapCount(grid, 1).And.HaveMissingObservationCount(grid, 2)
            .And.HaveGapBetween(H(1), H(3)).And.HaveSameGapsAs(series, grid).And.BeComplete([H(0), H(3)]);

        var different = Create<int>(Granularity.Hour);
        different[H(0)] = 0;
        different[H(2)] = 3;
        using var scope = new AssertionScope();
        view.Should().HaveGapCount(2).And.HaveSameGapsAs(different, H(0), H(4));
        Assert.Equal(
            [Assert.Throws<TimeSeriesAssertionException>(() => SeriesAssert.HasGapCount(view, 2)).Message,
             Assert.Throws<TimeSeriesAssertionException>(() => SeriesAssert.HasSameGapsAs(different, view, H(0), H(4))).Message],
            scope.Discard());

        var failure = new InvalidOperationException("Expected grid failed to enumerate.");
        IEnumerable<Stamp> BrokenGrid()
        {
            yield return H(0);
            throw failure;
        }

        Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => view.Should().BeComplete(BrokenGrid())));
    }

    [Theory]
    [InlineData(TimeSeriesProfile.Performance)]
    [InlineData(TimeSeriesProfile.Balanced)]
    [InlineData(TimeSeriesProfile.MemoryEfficient)]
    public void InternalGapsCountOutagesSeparatelyFromMissingSlotsAndKeepStoredZero(TimeSeriesProfile profile)
    {
        var series = Create<int>(Granularity.Hour, profile);
        series[H(0)] = 0;
        series[H(3)] = 7;
        series[H(5)] = 0;
        var view = new ReadOnly<int>(series);

        SeriesAssert.HasGaps(view);
        SeriesAssert.HasGapCount(view, 2);
        SeriesAssert.HasMissingObservationCount(view, 3);
        SeriesAssert.HasGapBetween(view, H(1), H(3));
        SeriesAssert.HasGapBetween(view, H(4), H(5));
        SeriesAssert.HasGapBetween(view, H(2), H(3));

        Fails(() => SeriesAssert.HasNoGaps(view), "gap", "Expected 0", "Actual 2",
            $"[{ShowH(1)}, {ShowH(3)})", "Calendar UTC");
        Fails(() => SeriesAssert.HasGapCount(view, 1), "gap count mismatch", "Expected 1", "Actual 2",
            "missing 3 of 6 slots in 2 gap(s)");
        Fails(() => SeriesAssert.HasMissingObservationCount(view, 2), "missing observation count mismatch",
            "Expected 2", "Actual 3", $"[{ShowH(1)}, {ShowH(3)})");
        Fails(() => SeriesAssert.HasGapBetween(view, H(1), H(4)), "Expected 3 missing", "Actual 2",
            $"present observation at {ShowH(3)}");
        Fails(() => SeriesAssert.HasGapBetween(view, H(0), H(1)), $"present observation at {ShowH(0)}");
    }

    [Fact]
    public void EmptyAndSingletonRegularSeriesHaveNoInternalGaps()
    {
        var series = Create<double>(Granularity.Hour);
        var view = new ReadOnly<double>(series);
        SeriesAssert.HasNoGaps(view);
        SeriesAssert.HasGapCount(view, 0);
        SeriesAssert.HasMissingObservationCount(view, 0);
        Fails(() => SeriesAssert.HasGaps(view), "Expected at least one gap", "Actual 0");

        series[H(4)] = 0;
        SeriesAssert.HasNoGaps(view);
        SeriesAssert.HasGapCount(view, 0);
        Fails(() => SeriesAssert.HasGaps(view), "Expected at least one gap");
    }

    [Fact]
    public void GapPatternsCompareMissingSlotsAndIgnoreValues()
    {
        var expected = Create<int>(Granularity.Hour);
        expected[H(0)] = 1;
        expected[H(3)] = 2;
        expected[H(5)] = 3;
        var actual = Create<int>(Granularity.Hour, TimeSeriesProfile.MemoryEfficient);
        actual[H(0)] = 0;
        actual[H(3)] = -9;
        actual[H(5)] = 0;

        SeriesAssert.HasSameGapsAs(new ReadOnly<int>(expected), new ReadOnly<int>(actual), H(0), H(6));
        SeriesAssert.HasSameGapsAs(expected, actual, H(-2), H(8));

        actual[H(4)] = 0;
        Fails(() => SeriesAssert.HasSameGapsAs(expected, actual, H(0), H(6)), "gap pattern mismatch",
            $"first conflict at {ShowH(4)}", "Expected absent", "Actual present",
            "Expected missing 3 of 6 slots in 2 gap(s)", "Actual missing 2 of 6 slots in 1 gap(s)");
        SeriesAssert.HasSameGapsAs(expected, actual, H(0), H(4));
        Fails(() => SeriesAssert.HasSameGapsAs(actual, expected, H(0), H(6)), "Expected present", "Actual absent");

        var daily = Create<int>(Granularity.Day);
        Fails(() => SeriesAssert.HasSameGapsAs(expected, daily, H(0), H(6)), "grid mismatch", "Expected Hour", "Actual Day");
    }

    [Fact]
    public void CompletenessRequiresEndpointsThatInternalContinuityIgnores()
    {
        var series = Create<int>(Granularity.Hour);
        series[H(1)] = 0;
        series[H(2)] = 0;
        series[H(3)] = 5;
        var view = new ReadOnly<int>(series);

        SeriesAssert.HasNoGaps(view);
        SeriesAssert.IsCompleteBetween(view, H(1), H(4));
        SeriesAssert.IsCompleteBetween(view, H(2), H(3));
        Fails(() => SeriesAssert.IsCompleteBetween(view, H(0), H(5)), "incomplete",
            $"[{ShowH(0)}, {ShowH(5)})", "Expected 5", "Actual 3", "missing 2 of 5 slots in 2 gap(s)",
            $"[{ShowH(0)}, {ShowH(1)})", "Calendar UTC");
        Fails(() => SeriesAssert.IsCompleteBetween(view, H(1), H(5)), $"[{ShowH(4)}, {ShowH(5)})");

        var empty = new ReadOnly<int>(Create<int>(Granularity.Hour));
        Fails(() => SeriesAssert.IsCompleteBetween(empty, H(0), H(1)), "Expected 1", "Actual 0");
        SeriesAssert.HasGapBetween(empty, H(0), H(1));
    }

    [Fact]
    public void BoundedStepwiseSeriesKeepInclusiveLimitsWhileWindowsStayHalfOpen()
    {
        var series = Create<int>(Granularity.Hour);
        series.SetSegment(H(0), H(5), 4);
        series[H(3)] = 9;

        SeriesAssert.HasChangePointCount(series, H(0), H(4), 3);
        SeriesAssert.HasNoGaps(series);
        SeriesAssert.IsCompleteBetween(series, H(0), H(5));
        Fails(() => SeriesAssert.IsCompleteBetween(series, H(0), H(6)), $"[{ShowH(5)}, {ShowH(6)})");
    }

    [Fact]
    public void ScansStopAtTheLastRepresentableSlot()
    {
        var last = new DateTimeOffset(9999, 12, 31, 23, 0, 0, TimeSpan.Zero);
        var series = Create<int>(Granularity.Hour);
        series[At(last.AddHours(-2))] = 1;
        series[At(last)] = 2;

        SeriesAssert.HasGapCount(series, 1);
        SeriesAssert.HasMissingObservationCount(series, 1);
        SeriesAssert.HasGapBetween(series, At(last.AddHours(-1)), At(last));
        Fails(() => SeriesAssert.HasNoGaps(series), $"[{Show(last.AddHours(-1))}, {Show(last)})");

        var monthly = Create<int>(Granularity.Month);
        monthly[At(new DateTimeOffset(9999, 10, 1, 0, 0, 0, TimeSpan.Zero))] = 1;
        monthly[At(new DateTimeOffset(9999, 12, 1, 0, 0, 0, TimeSpan.Zero))] = 1;
        SeriesAssert.HasGapCount(monthly, 1);
    }

    [Fact]
    public void InvalidWindowsCountsAndGridsThrowBeforeReadingObservations()
    {
        var view = new ReadOnly<int>(Create<int>(Granularity.Hour), forbidReads: true);
        var other = new ReadOnly<int>(Create<int>(Granularity.Hour), forbidReads: true);
        Assert.Throws<ArgumentNullException>(() => SeriesAssert.HasGaps<int>(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => SeriesAssert.HasGapCount(view, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => SeriesAssert.HasMissingObservationCount(view, -1));
        Assert.ThrowsAny<ArgumentException>(() => SeriesAssert.IsCompleteBetween(view, H(2), H(2)));
        Assert.ThrowsAny<ArgumentException>(() => SeriesAssert.IsCompleteBetween(view, H(3), H(2)));
        Assert.ThrowsAny<ArgumentException>(() => SeriesAssert.HasGapBetween(view, H(2), H(1)));
        Assert.ThrowsAny<ArgumentException>(() => SeriesAssert.HasSameGapsAs(view, other, H(2), H(2)));
        var offGrid = At(Origin.AddMinutes(30));
        Assert.ThrowsAny<ArgumentException>(() => SeriesAssert.IsCompleteBetween(view, offGrid, H(2)));
        Assert.ThrowsAny<ArgumentException>(() => SeriesAssert.HasGapBetween(view, H(0), offGrid));
        Assert.ThrowsAny<ArgumentException>(() => SeriesAssert.IsComplete(view, Array.Empty<Stamp>()));
        Assert.ThrowsAny<ArgumentException>(() => SeriesAssert.IsComplete(view, [H(1), H(1)]));
        Assert.ThrowsAny<ArgumentException>(() => SeriesAssert.IsComplete(view, [H(2), H(1)]));
        Assert.ThrowsAny<ArgumentException>(() => SeriesAssert.IsComplete(view, [H(1), offGrid]));
        Assert.ThrowsAny<ArgumentException>(() => SeriesAssert.HasGapCount(view, [H(1)], -1));

        var irregular = new ReadOnly<int>(CreateIrregular<int>(), forbidReads: true);
        Assert.Throws<NotSupportedException>(() => SeriesAssert.HasNoGaps(irregular));
        Assert.Throws<NotSupportedException>(() => SeriesAssert.IsCompleteBetween(irregular, H(0), H(1)));
#if NODATIME
        Assert.ThrowsAny<ArgumentException>(() => SeriesAssert.IsComplete(irregular, [H(0).PlusNanoseconds(1)]));
#endif
    }

    [Fact]
    public void IrregularSeriesUseAnExplicitExpectedGridAndExtrasDoNotFillMissingSlots()
    {
        var series = CreateIrregular<double>();
        var t0 = Origin.AddSeconds(7);
        series[At(t0)] = 0;
        series[At(t0.AddSeconds(5))] = 1;
        series[At(t0.AddSeconds(61))] = 2;
        series[At(t0.AddMinutes(3))] = 3;
        var view = new ReadOnly<double>(series);
        Stamp[] grid = [At(t0), At(t0.AddMinutes(1)), At(t0.AddMinutes(2)), At(t0.AddMinutes(3))];
        Stamp[] sparse = [At(t0), At(t0.AddSeconds(5)), At(t0.AddMinutes(3))];

        SeriesAssert.IsComplete(view, sparse);
        SeriesAssert.HasGapCount(view, grid, 1);
        SeriesAssert.HasMissingObservationCount(view, grid, 2);
        Fails(() => SeriesAssert.IsComplete(view, grid), "incomplete", "Expected 4", "Actual 2",
            "missing 2 of 4 slots in 1 gap(s)", $"[{Show(t0.AddMinutes(1))}, {Show(t0.AddMinutes(3))})");
        Fails(() => SeriesAssert.HasGapCount(view, grid, 0), "Expected 0", "Actual 1");
        Fails(() => SeriesAssert.HasMissingObservationCount(view, grid, 1), "Expected 1", "Actual 2");

        var other = CreateIrregular<double>();
        other[At(t0)] = 5;
        other[At(t0.AddMinutes(3))] = 5;
        SeriesAssert.HasSameGapsAs(other, view, grid);
        other[At(t0.AddMinutes(2))] = 5;
        Fails(() => SeriesAssert.HasSameGapsAs(other, view, grid), $"first conflict at {Show(t0.AddMinutes(2))}",
            "Expected present", "Actual absent");

        var hourly = Create<int>(Granularity.Hour);
        hourly[H(0)] = 0;
        SeriesAssert.IsComplete(hourly, [H(0)]);
        Fails(() => SeriesAssert.IsComplete(hourly, [H(0), H(2)]), "Expected 2", "Actual 1", $"[{ShowH(2)}, {ShowH(2)}]");
    }

    [Fact]
    public void UtcNameDoesNotOverrideNonzeroRulesInReadOnlySources()
    {
        var native = TimeZoneInfo.CreateCustomTimeZone("UTC", TimeSpan.FromHours(1), "Test", "Test");
#if NODATIME
        var zone = global::NodaTime.TimeZones.BclDateTimeZone.FromTimeZoneInfo(native);
#else
        var zone = native;
#endif
        var series = Create<int>(Granularity.Day, zone: zone);
        var first = H(-1);
        var second = H(23);
        series[first] = series[second] = 4;
        var view = new ReadOnly<int>(series);
        Assert.Equal("UTC", view.CalendarId);
        SeriesAssert.IsCompleteBetween(view, first, H(47));
        SeriesAssert.HasChangePointCount(view, first, second, 1);

        var utc = Create<int>(Granularity.Day);
        Assert.Throws<InvalidOperationException>(() => view.WithMetadata(1) + utc.WithMetadata(2));
        Assert.Throws<InvalidOperationException>(() => series.WithMetadata(1) + new ReadOnly<int>(utc).WithMetadata(2));
    }

    // Europe/Berlin moves from +01:00 to +02:00 at 01:00Z on 29 March 2026
    // and back at 01:00Z on 25 October 2026.
    [Theory]
    [InlineData(3, 29, 23, 23, 2)]
    [InlineData(10, 25, 25, 22, 1)]
    [InlineData(6, 15, 24, 22, 2)]
    public void LocalDaysOnTransitionsHaveTheirActualHourlySlots(int month, int day, int hours, int startUtcHour,
        int removedOffset)
    {
        var berlin = Find("Europe/Berlin");
        var start = new DateTimeOffset(2026, month, day, 0, 0, 0, TimeSpan.Zero).AddDays(-1).AddHours(startUtcHour);
        var end = start.AddHours(hours);
        foreach (var profile in new[] { TimeSeriesProfile.Performance, TimeSeriesProfile.Balanced, TimeSeriesProfile.MemoryEfficient })
        {
            var series = Create<int>(Granularity.Hour, profile, berlin);
            for (var i = 0; i < hours; i++)
                series[At(start.AddHours(i))] = i % 3 == 0 ? 0 : i;
            var view = new ReadOnly<int>(series);

            SeriesAssert.IsCompleteBetween(view, At(start), At(end));
            view.Should().BeCompleteBetween(At(start), At(end)).And.HaveNoGaps();
            SeriesAssert.HasNoGaps(view);
            Fails(() => SeriesAssert.IsCompleteBetween(view, At(start), At(end.AddHours(1))),
                $"Expected {hours + 1}", $"Actual {hours}", "Calendar Europe/Berlin");

            // The removed slot starts at 01:00Z: local 03:00+02:00 in March, the second 02:00+01:00 in October.
            var removed = new DateTimeOffset(2026, month, day, 1, 0, 0, TimeSpan.Zero);
            series.Remove(At(removed));
            var local = TimeSpan.FromHours(removedOffset);
            Fails(() => SeriesAssert.IsCompleteBetween(view, At(start), At(end)), $"Expected {hours}",
                $"Actual {hours - 1}", $"[{Show(removed, local)}, {Show(removed.AddHours(1), local)})");
            var failure = Assert.Throws<TimeSeriesAssertionException>(
                () => SeriesAssert.IsCompleteBetween(view, At(start), At(end)));
            using var scope = new AssertionScope();
            view.Should().BeCompleteBetween(At(start), At(end)).And.HaveMissingObservationCount(1);
            Assert.Equal(failure.Message, Assert.Single(scope.Discard()));
            SeriesAssert.HasGapBetween(view, At(removed), At(removed.AddHours(1)));
            SeriesAssert.HasGapCount(view, 1);
        }
    }

    [Theory]
    [InlineData(3, 29, 92, -1)]
    [InlineData(10, 25, 100, -2)]
    [InlineData(6, 15, 96, -2)]
    public void LocalDaysOnTransitionsHaveTheirActualQuarterHourSlots(int month, int day, int slots, int startUtcHours)
    {
        var berlin = Find("Europe/Berlin");
        var start = new DateTimeOffset(2026, month, day, 0, 0, 0, TimeSpan.Zero).AddHours(startUtcHours);
        var end = start.AddMinutes(15 * slots);
        var series = Create<decimal>(Granularity.QuaterHour, zone: berlin);
        for (var i = 0; i < slots; i++)
            series[At(start.AddMinutes(15 * i))] = 0m;

        SeriesAssert.IsCompleteBetween(series, At(start), At(end));
        SeriesAssert.HasMissingObservationCount(series, 0);
        var removed = new DateTimeOffset(2026, month, day, 1, 15, 0, TimeSpan.Zero);
        series.Remove(At(removed));
        Fails(() => SeriesAssert.IsCompleteBetween(series, At(start), At(end)), $"Expected {slots}",
            $"Actual {slots - 1}", $"missing 1 of {slots} slots in 1 gap(s)");
        SeriesAssert.HasGapBetween(series, At(removed), At(removed.AddMinutes(15)));
    }

    [Fact]
    public void LocalDailyBoundariesFollowBothTransitions()
    {
        var berlin = Find("Europe/Berlin");
        DateTimeOffset[] spring =
        [
            new(2026, 3, 27, 23, 0, 0, TimeSpan.Zero), new(2026, 3, 28, 23, 0, 0, TimeSpan.Zero),
            new(2026, 3, 29, 22, 0, 0, TimeSpan.Zero), new(2026, 3, 30, 22, 0, 0, TimeSpan.Zero),
        ];
        DateTimeOffset[] autumn =
        [
            new(2026, 10, 23, 22, 0, 0, TimeSpan.Zero), new(2026, 10, 24, 22, 0, 0, TimeSpan.Zero),
            new(2026, 10, 25, 23, 0, 0, TimeSpan.Zero), new(2026, 10, 26, 23, 0, 0, TimeSpan.Zero),
        ];
        foreach (var (days, end) in new[] { (spring, new DateTimeOffset(2026, 3, 31, 22, 0, 0, TimeSpan.Zero)),
                     (autumn, new DateTimeOffset(2026, 10, 27, 23, 0, 0, TimeSpan.Zero)) })
        {
            var series = Create<int>(Granularity.Day, zone: berlin);
            foreach (var at in days)
                series[At(at)] = 0;
            var view = new ReadOnly<int>(series);

            SeriesAssert.IsCompleteBetween(view, At(days[0]), At(end));
            SeriesAssert.HasNoGaps(view);
            series.Remove(At(days[2]));
            SeriesAssert.HasGapBetween(view, At(days[2]), At(days[3]));
            SeriesAssert.HasGapCount(view, 1);
            Fails(() => SeriesAssert.IsCompleteBetween(view, At(days[0]), At(end)), "Expected 4", "Actual 3",
                Show(days[2], TimeSpan.FromHours(days[2].Hour == 22 ? 2 : 1)));
            Assert.ThrowsAny<ArgumentException>(() => SeriesAssert.IsCompleteBetween(view, At(days[0].AddHours(1)), At(end)));
        }
    }

    [Fact]
    public void CalendarMonthsAndLeapYearsUseActualBoundaries()
    {
        var february = Create<int>(Granularity.Day);
        var first = new DateTimeOffset(2024, 2, 1, 0, 0, 0, TimeSpan.Zero);
        for (var i = 0; i < 29; i++)
            february[At(first.AddDays(i))] = 0;
        var march = new DateTimeOffset(2024, 3, 1, 0, 0, 0, TimeSpan.Zero);
        SeriesAssert.IsCompleteBetween(february, At(first), At(march));
        february.Remove(At(new DateTimeOffset(2024, 2, 29, 0, 0, 0, TimeSpan.Zero)));
        Fails(() => SeriesAssert.IsCompleteBetween(february, At(first), At(march)), "Expected 29", "Actual 28",
            $"[{Show(new DateTimeOffset(2024, 2, 29, 0, 0, 0, TimeSpan.Zero))}, {Show(march)})");

        var berlin = Find("Europe/Berlin");
        DateTimeOffset[] months =
        [
            new(2026, 2, 28, 23, 0, 0, TimeSpan.Zero), new(2026, 3, 31, 22, 0, 0, TimeSpan.Zero),
            new(2026, 4, 30, 22, 0, 0, TimeSpan.Zero),
        ];
        var monthly = Create<int>(Granularity.Month, zone: berlin);
        monthly[At(months[0])] = 0;
        monthly[At(months[2])] = 0;
        var view = new ReadOnly<int>(monthly);
        SeriesAssert.HasGapCount(view, 1);
        SeriesAssert.HasGapBetween(view, At(months[1]), At(months[2]));
        Fails(() => SeriesAssert.HasNoGaps(view), $"[{Show(months[1], TimeSpan.FromHours(2))}, {Show(months[2], TimeSpan.FromHours(2))})");

        var utcMonths = Create<int>(Granularity.Month);
        utcMonths[At(new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero))] = 0;
        utcMonths[At(new DateTimeOffset(2024, 12, 1, 0, 0, 0, TimeSpan.Zero))] = 0;
        SeriesAssert.HasMissingObservationCount(utcMonths, 10);
        Fails(() => SeriesAssert.IsCompleteBetween(utcMonths, At(new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero)),
            At(new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero))), "Expected 12", "Actual 2");
    }

#if NODATIME
    private sealed class ReadOnly<T>(IReadOnlyNodaTimeSeries<T> series, bool forbidReads = false) : IReadOnlyNodaTimeSeries<T>
        where T : struct, INumber<T>
    {
        public Granularity Granularity => series.Granularity;
        public DateTimeZone? TimeZone => series.TimeZone;
        public string CalendarId => series.CalendarId;
        public int Count => series.Count;
        public Stamp MinDate => series.MinDate;
        public Stamp MaxDate => series.MaxDate;
        public T this[Stamp timestamp] => series[timestamp];
        public bool TryGetValue(Stamp timestamp, out T value) =>
            forbidReads ? throw new InvalidOperationException("Invalid inputs must be rejected before lookups.") : series.TryGetValue(timestamp, out value);
        public IEnumerable<NodaTimeSeriesPoint<T>> GetUtcPoints() =>
            forbidReads ? throw new InvalidOperationException("Invalid inputs must be rejected before enumeration.") : series.GetUtcPoints();
    }
#else
    private sealed class ReadOnly<T>(IReadOnlyTimeSeries<T> series, bool forbidReads = false) : IReadOnlyTimeSeries<T>
        where T : struct, INumber<T>
    {
        public Granularity Granularity => series.Granularity;
        public TimeZoneInfo? TimeZone => series.TimeZone;
        public string CalendarId => series.CalendarId;
        public int Count => series.Count;
        public Stamp MinDate => series.MinDate;
        public Stamp MaxDate => series.MaxDate;
        public T this[Stamp timestamp] => series[timestamp];
        public bool TryGetValue(Stamp timestamp, out T value) =>
            forbidReads ? throw new InvalidOperationException("Invalid inputs must be rejected before lookups.") : series.TryGetValue(timestamp, out value);
        public IEnumerable<TimeSeriesPoint<T>> GetUtcPoints() =>
            forbidReads ? throw new InvalidOperationException("Invalid inputs must be rejected before enumeration.") : series.GetUtcPoints();
    }
#endif

    private static void Fails(Action assertion, params string[] fragments)
    {
        var failure = Assert.Throws<TimeSeriesAssertionException>(assertion);
        foreach (var fragment in fragments)
            Assert.Contains(fragment, failure.Message);
    }
}
