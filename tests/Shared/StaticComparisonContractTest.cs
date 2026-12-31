using System.Numerics;
using Aion.Testing;
using FluentAssertions;
using FluentAssertions.Execution;
#if NODATIME
using Aion.NodaTime;
using Aion.NodaTime.Testing;
using NodaTime;
using SeriesAssert = Aion.NodaTime.Testing.NodaTimeSeriesAssert;
using Stamp = NodaTime.Instant;
using Zone = NodaTime.DateTimeZone;
#else
using SeriesAssert = Aion.Testing.TimeSeriesAssert;
using Stamp = System.DateTimeOffset;
using Zone = System.TimeZoneInfo;
#endif

namespace Aion.Contracts;

public sealed class StaticComparisonContractTest
{
#if NODATIME
    private static NodaTimeSeries<T> Create<T>(Granularity granularity = Granularity.Hour,
        TimeSeriesProfile profile = TimeSeriesProfile.Performance, Zone? zone = null) where T : struct, INumber<T> =>
        NodaTimeSeries<T>.Create(granularity, profile, timeZone: zone);
    private static Stamp At(int hour) => Instant.FromDateTimeOffset(DateTimeOffset.UnixEpoch.AddHours(hour));
    private static Stamp AtTicks(long ticks) => Instant.FromDateTimeOffset(DateTimeOffset.UnixEpoch.AddTicks(ticks));
    private static Zone Berlin => DateTimeZoneProviders.Tzdb["Europe/Berlin"];
    private static Zone UtcAlias => DateTimeZoneProviders.Tzdb["Etc/UTC"];
    private static string Format(int hour) =>
        global::NodaTime.Text.InstantPattern.ExtendedIso.Format(At(hour));
#else
    private static TimeSeries<T> Create<T>(Granularity granularity = Granularity.Hour,
        TimeSeriesProfile profile = TimeSeriesProfile.Performance, Zone? zone = null) where T : struct, INumber<T> =>
        TimeSeries<T>.Create(granularity, profile, timeZone: zone);
    private static Stamp At(int hour) => DateTimeOffset.UnixEpoch.AddHours(hour);
    private static Stamp AtTicks(long ticks) => DateTimeOffset.UnixEpoch.AddTicks(ticks);
    private static Zone Berlin => TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
    private static Zone UtcAlias => TimeZoneInfo.FindSystemTimeZoneById("Etc/UTC");
    private static string Format(int hour) => At(hour).ToString("O", System.Globalization.CultureInfo.InvariantCulture);
#endif

    [Fact]
    public void EqualAlignsByInstantAndReportsMissingAndUnexpectedObservationsSeparately()
    {
        var expected = Create<int>();
        var actual = Create<int>(profile: TimeSeriesProfile.MemoryEfficient);
        for (var hour = 0; hour < 6; hour++)
            expected[At(hour)] = hour * 10;
        for (var hour = 0; hour < 6; hour++)
        {
            if (hour != 2)
                actual[At(hour)] = hour * 10;
        }

        actual[At(7)] = 0;
        var view = new ReadOnlyProjection<int>(actual);

        var failure = Fails(() => SeriesAssert.Equal(expected, view),
            "2 differing instants",
            $"missing at {Format(2)}. Expected 20. Actual absent.",
            $"unexpected at {Format(7)}. Expected absent. Actual 0.");
        Assert.DoesNotContain("value mismatch", failure.Message);

        actual[At(2)] = 20;
        actual.Remove(At(7));
        SeriesAssert.Equal(expected, view);
        SeriesAssert.Equal(Create<int>(), new ReadOnlyProjection<int>(Create<int>(profile: TimeSeriesProfile.Balanced)));
    }

    private static void Compare<T>(T expectedValue, T actualValue, Action<ReadOnlyProjection<T>, ReadOnlyProjection<T>> assertion)
        where T : struct, INumber<T>
    {
        var expected = Create<T>();
        var actual = Create<T>();
        expected[At(0)] = expectedValue;
        actual[At(0)] = actualValue;
        assertion(new ReadOnlyProjection<T>(expected), new ReadOnlyProjection<T>(actual));
    }

    [Fact]
    public void RelativeToleranceIsAFractionOfTheExpectedMagnitudeAndIncludesItsBoundary()
    {
        Compare(100, 101, (e, a) => SeriesAssert.Equal(e, a, 0, relativeTolerance: 0.01));
        Compare(-100, -101, (e, a) => SeriesAssert.Equal(e, a, 0, relativeTolerance: 0.01));
        Compare(100m, 101m, (e, a) => SeriesAssert.Equal(e, a, 0m, relativeTolerance: 0.01));
        Compare(100d, 101d, (e, a) => SeriesAssert.Equal(e, a, 0d, relativeTolerance: 0.01));
        Compare(10, 13, (e, a) => SeriesAssert.Equal(e, a, 0, relativeTolerance: 0.3));

        Compare(100, 101, (e, a) => Fails(() => SeriesAssert.Equal(e, a, 0, relativeTolerance: 0.0099),
            "value mismatch", "Expected 100. Actual 101. Difference 1. Tolerance 0.99 (absolute 0, relative 0.0099)."));
        Compare(100m, 101m, (e, a) => Fails(() => SeriesAssert.Equal(e, a, 0m, relativeTolerance: 0.0099), "Tolerance 0.99"));
        Compare(100d, 101d, (e, a) => Fails(() => SeriesAssert.Equal(e, a, 0d, relativeTolerance: 0.0099), "Difference 1."));
    }

    [Fact]
    public void FluentComparisonKeepsExpectedMagnitudeAndReportsMultipleFailuresInOrder()
    {
        Compare(100, 101, (expected, actual) =>
        {
            var assertions = actual.Should();
            Assert.Same(assertions, assertions.BeEquivalentTo(expected, 0, relativeTolerance: 0.01).And);
            assertions.HaveSameTimestampsAs(expected).And.HaveSameCalendarAs(expected)
                .And.HaveSameValuesAs(expected, tolerance: 1);

            var comparison = Fails(() => SeriesAssert.Equal(expected, actual, 0, relativeTolerance: 0.0099),
                "Expected 100. Actual 101.", "Tolerance 0.99");
            var values = Fails(() => SeriesAssert.ValuesEqual(expected, actual), "Expected 100. Actual 101.");
            using var scope = new AssertionScope();
            assertions.BeEquivalentTo(expected, 0, relativeTolerance: 0.0099).And.HaveSameValuesAs(expected);
            Assert.Equal([comparison.Message, values.Message], scope.Discard());

            var invalid = Assert.Throws<ArgumentOutOfRangeException>(
                () => assertions.BeEquivalentTo(expected, 0, relativeTolerance: double.NaN));
            Assert.Equal("relativeTolerance", invalid.ParamName);
        });
    }

    [Fact]
    public void AbsoluteToleranceAloneAppliesAtExpectedZeroAndCombinesWithRelativeAsTheLargerBound()
    {
        Compare(0, 1, (e, a) => Fails(() => SeriesAssert.Equal(e, a, 0, relativeTolerance: 10), "Tolerance 0 (absolute 0"));
        Compare(0, 1, (e, a) => SeriesAssert.Equal(e, a, 1, relativeTolerance: 10));
        Compare(0d, -0.5d, (e, a) => SeriesAssert.Equal(e, a, 0.5d, relativeTolerance: 0));

        Compare(100, 105, (e, a) => SeriesAssert.Equal(e, a, 5, relativeTolerance: 0.01));
        Compare(100, 106, (e, a) => Fails(() => SeriesAssert.Equal(e, a, 5, relativeTolerance: 0.01), "Tolerance 5 (absolute 5, relative 0.01)"));
        Compare(1000, 1010, (e, a) => SeriesAssert.Equal(e, a, 5, relativeTolerance: 0.01));
        Compare(1000, 1011, (e, a) => Fails(() => SeriesAssert.Equal(e, a, 5, relativeTolerance: 0.01), "Tolerance 10 (absolute 5"));

        Compare(1.25m, 1.5m, (e, a) => SeriesAssert.Equal(e, a, tolerance: 0.25m));
        Compare(1.25m, 1.5m, (e, a) => Fails(() => SeriesAssert.Equal(e, a, tolerance: 0.24m), "Difference 0.25", "Tolerance 0.24."));
        Compare(7, 8, (e, a) => Fails(() => SeriesAssert.Equal(e, a), "Expected 7. Actual 8. Difference 1. Tolerance 0."));
    }

    [Fact]
    public void ExtremeIntegersAndDecimalsAreComparedExactlyWithoutOverflow()
    {
        Compare(int.MinValue, int.MaxValue, (e, a) => Fails(() => SeriesAssert.Equal(e, a, int.MaxValue),
            "Difference 4294967295", "Tolerance 2147483647."));
        Compare(int.MinValue, int.MaxValue, (e, a) => Fails(() => SeriesAssert.Equal(e, a, 0, relativeTolerance: 1),
            "Tolerance 2147483648 (absolute 0, relative 1)"));
        Compare(int.MinValue, int.MaxValue, (e, a) => SeriesAssert.Equal(e, a, 0, relativeTolerance: 2));
        Compare(0u, uint.MaxValue, (e, a) => SeriesAssert.Equal(e, a, uint.MaxValue));
        Compare(uint.MaxValue, 0u, (e, a) => Fails(() => SeriesAssert.Equal(e, a, uint.MaxValue - 1), "Difference 4294967295"));
        Compare(ulong.MaxValue, ulong.MaxValue - 1, (e, a) => Fails(() => SeriesAssert.Equal(e, a, 0ul, relativeTolerance: 1e-20)));
        Compare(ulong.MaxValue, ulong.MaxValue - 1, (e, a) => SeriesAssert.Equal(e, a, 0ul, relativeTolerance: 1e-19));
        Compare(9_007_199_254_740_993L, 9_007_199_254_740_992L, (e, a) => Fails(() => SeriesAssert.Equal(e, a), "Difference 1."));
        Compare(9_007_199_254_740_993L, 9_007_199_254_740_992L, (e, a) => Fails(
            () => SeriesAssert.Equal(e, a, 0L, relativeTolerance: 1e-16), "Difference 1."));
        Compare(decimal.MinValue, decimal.MaxValue, (e, a) => Fails(() => SeriesAssert.Equal(e, a, decimal.MaxValue),
            "Difference 158456325028528675187087900670"));
        Compare(decimal.MinValue, decimal.MaxValue, (e, a) => SeriesAssert.Equal(e, a, 0m, relativeTolerance: 2));
        Compare(0.1000000000000000000000000001m, 0.1m, (e, a) => Fails(() => SeriesAssert.Equal(e, a), "Difference 0.0000000000000000000000000001"));
    }

    [Fact]
    public void NonfiniteValuesMatchOnlyWhenIdenticalAndNaNNeverMatches()
    {
        Compare(double.PositiveInfinity, double.PositiveInfinity, (e, a) => SeriesAssert.Equal(e, a));
        Compare(double.NegativeInfinity, double.NegativeInfinity, (e, a) => SeriesAssert.Equal(e, a, 1d, relativeTolerance: 1));
        Compare(0d, -0d, (e, a) => SeriesAssert.Equal(e, a));
        Compare(double.NaN, double.NaN, (e, a) => Fails(() => SeriesAssert.Equal(e, a, 1d, relativeTolerance: 1),
            "Expected NaN. Actual NaN. Difference undefined for nonfinite values"));
        Compare(1d, double.NaN, (e, a) => Fails(() => SeriesAssert.Equal(e, a, double.MaxValue)));
        Compare(double.PositiveInfinity, double.NegativeInfinity, (e, a) => Fails(() => SeriesAssert.Equal(e, a, double.MaxValue)));
        Compare(double.MaxValue, double.PositiveInfinity, (e, a) => Fails(() => SeriesAssert.Equal(e, a, double.MaxValue)));
        Compare(float.MaxValue, -float.MaxValue, (e, a) => Fails(() => SeriesAssert.Equal(e, a, float.MaxValue),
            "Difference outside the numeric type's range"));
        Compare(double.MaxValue, -double.MaxValue, (e, a) => SeriesAssert.Equal(e, a, 0d, relativeTolerance: 2));
    }

    [Fact]
    public void InvalidTolerancesAreRejectedBeforeReadingObservations()
    {
        var view = new ReadOnlyProjection<double>(Create<double>(), forbidReads: true);
        var other = new ReadOnlyProjection<double>(Create<double>(), forbidReads: true);
        Assert.Throws<ArgumentNullException>(() => SeriesAssert.Equal(null!, other));
        Assert.Throws<ArgumentNullException>(() => SeriesAssert.Equal(view, null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => SeriesAssert.Equal(view, other, -1d));
        Assert.Throws<ArgumentOutOfRangeException>(() => SeriesAssert.Equal(view, other, double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => SeriesAssert.Equal(view, other, double.PositiveInfinity, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => SeriesAssert.Equal(view, other, 0d, -0.01));
        Assert.Throws<ArgumentOutOfRangeException>(() => SeriesAssert.Equal(view, other, 0d, double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => SeriesAssert.Equal(view, other, 0d, double.PositiveInfinity));
        var ints = new ReadOnlyProjection<int>(Create<int>(), forbidReads: true);
        Assert.Throws<ArgumentOutOfRangeException>(() => SeriesAssert.Equal(ints, ints, -1, 0.5));
    }

    [Fact]
    public void PointLookupsShareTheValueRules()
    {
        var series = Create<int>();
        series[At(0)] = int.MaxValue;
        Fails(() => SeriesAssert.ValueAtCloseTo(series, At(0), int.MinValue, int.MaxValue), "Difference 4294967295.");
        var doubles = Create<double>();
        doubles[At(0)] = double.NaN;
        Fails(() => SeriesAssert.ValueAtCloseTo(doubles, At(0), double.NaN, 1d), "Difference undefined for nonfinite values");
    }

    [Fact]
    public void LargeMismatchesReportTotalABoundedSampleAndStayAlignedAfterAnInsertion()
    {
        var expected = Create<int>(profile: TimeSeriesProfile.Balanced);
        var actual = Create<int>();
        for (var hour = 0; hour < 1000; hour++)
        {
            expected[At(hour)] = hour;
            actual[At(hour)] = hour < 500 ? hour : hour + 1;
        }

        actual[At(1000)] = 5;
        actual.Remove(At(3));

        var failure = Fails(() => SeriesAssert.Equal(expected, new ReadOnlyProjection<int>(actual)),
            "Time series observations differ: 502 differing instants. Showing the first 10.",
            $"missing at {Format(3)}. Expected 3. Actual absent.",
            $"value mismatch at {Format(500)}. Expected 500. Actual 501.",
            $"value mismatch at {Format(508)}.",
            "... 492 more omitted.");
        Assert.DoesNotContain(Format(509) + ".", failure.Message);
        Assert.DoesNotContain(Format(1000), failure.Message);
        Assert.DoesNotContain($"at {Format(4)}", failure.Message);

        actual[At(3)] = 3;
        for (var hour = 500; hour < 1000; hour++)
            actual[At(hour)] = hour;
        Fails(() => SeriesAssert.Equal(expected, actual), "1 differing instant.", $"unexpected at {Format(1000)}");
        Assert.DoesNotContain("omitted", Assert.Throws<TimeSeriesAssertionException>(() => SeriesAssert.Equal(expected, actual)).Message);
    }

    [Fact]
    public void PeriodMismatchFailsExplicitlyWithoutComparingObservations()
    {
        var hourly = new ReadOnlyProjection<int>(Create<int>(), forbidReads: true);
        var daily = new ReadOnlyProjection<int>(Create<int>(Granularity.Day), forbidReads: true);
        Fails(() => SeriesAssert.Equal(hourly, daily), "granularity mismatch", "Expected Hour. Actual Day.");
    }

    [Fact]
    public void EqualIgnoresPresentationZoneAndComparesExactIrregularTicks()
    {
        var utc = Create<int>();
        var zoned = Create<int>(zone: Berlin, profile: TimeSeriesProfile.MemoryEfficient);
        utc[At(0)] = 1;
        utc[At(5)] = 0;
        zoned[At(0)] = 1;
        zoned[At(5)] = 0;
        SeriesAssert.Equal(utc, new ReadOnlyProjection<int>(zoned));

#if NODATIME
        var expected = NodaTimeSeries<int>.CreateIrregular();
        var actual = NodaTimeSeries<int>.CreateIrregular();
#else
        var expected = TimeSeries<int>.CreateIrregular();
        var actual = TimeSeries<int>.CreateIrregular();
#endif
        expected[AtTicks(1)] = 4;
        actual[AtTicks(1)] = 4;
        SeriesAssert.Equal(expected, actual);
        actual.Remove(AtTicks(1));
        actual[AtTicks(2)] = 4;
        Fails(() => SeriesAssert.Equal(expected, actual), "2 differing instants", "missing at", "unexpected at");
    }

    [Fact]
    public void RepeatedLocalHourObservationsAreComparedAsDistinctInstants()
    {
        // 2026-10-25 00:00 and 01:00 UTC are both 02:00 local time in Berlin.
        var expected = Create<int>(zone: Berlin);
        var actual = Create<int>(zone: Berlin);
        var first = At(Hours(2026, 10, 25, 0));
        var second = At(Hours(2026, 10, 25, 1));
        expected[first] = 1;
        expected[second] = 2;
        actual[first] = 1;
        actual[second] = 3;

#if NODATIME
        const string firstText = "2026-10-25T00:00:00Z";
        const string secondText = "2026-10-25T01:00:00Z";
#else
        const string firstText = "2026-10-25T02:00:00.0000000+02:00";
        const string secondText = "2026-10-25T02:00:00.0000000+01:00";
#endif
        var failure = Fails(() => SeriesAssert.Equal(expected, actual), "1 differing instant.",
            $"value mismatch at {secondText}. Expected 2. Actual 3.");
        Assert.DoesNotContain("missing", failure.Message);

        expected.Remove(first);
        actual.Remove(second);
        Fails(() => SeriesAssert.TimestampsEqual(expected, actual), "2 differing instants.",
            $"unexpected at {firstText}.", $"missing at {secondText}.");
    }

    private static int Hours(int year, int month, int day, int hour) =>
        (int)(new DateTimeOffset(year, month, day, hour, 0, 0, TimeSpan.Zero) - DateTimeOffset.UnixEpoch).TotalHours;

    [Fact]
    public void TimestampCheckIgnoresValuesAndReportsMissingAndUnexpectedInstants()
    {
        var expected = Create<int>();
        var actual = Create<int>(profile: TimeSeriesProfile.MemoryEfficient);
        expected[At(0)] = 1;
        expected[At(1)] = 2;
        actual[At(0)] = 100;
        actual[At(1)] = 0;
        SeriesAssert.TimestampsEqual(expected, new ReadOnlyProjection<int>(actual));

        actual.Remove(At(0));
        actual[At(2)] = 2;
        var failure = Fails(() => SeriesAssert.TimestampsEqual(expected, actual),
            "Time series timestamps differ: 2 differing instants.", $"missing at {Format(0)}.", $"unexpected at {Format(2)}.");
        Assert.DoesNotContain("value", failure.Message);
        using var scope = new AssertionScope();
        actual.Should().HaveSameTimestampsAs(expected);
        Assert.Equal(failure.Message, Assert.Single(scope.Discard()));
    }

    [Fact]
    public void ValueCheckComparesOrderedValuesAndIgnoresTimestampsAndPeriod()
    {
        var expected = Create<double>();
        var actual = Create<double>(Granularity.Day);
        expected[At(0)] = 1;
        expected[At(1)] = 0;
        expected[At(2)] = 100;
        actual[At(0)] = 1;
        actual[At(48)] = 0;
        actual[At(72)] = 101;
        var view = new ReadOnlyProjection<double>(actual);

        SeriesAssert.ValuesEqual(expected, view, absoluteTolerance: 0, relativeTolerance: 0.01);
        SeriesAssert.ValuesEqual(expected, view, tolerance: 1);
        Fails(() => SeriesAssert.ValuesEqual(expected, view),
            "Time series values differ: 1 differing position.", "value mismatch at index 2. Expected 100. Actual 101. Difference 1. Tolerance 0.");

        actual.Remove(At(48));
        actual[At(96)] = 7;
        actual[At(120)] = 8;
        Fails(() => SeriesAssert.ValuesEqual(expected, view, tolerance: 1),
            "3 differing positions", "value mismatch at index 1. Expected 0. Actual 101.",
            "value mismatch at index 2. Expected 100. Actual 7.", "unexpected at index 3. Expected absent. Actual 8.");
        actual.Remove(At(96));
        actual.Remove(At(120));
        Fails(() => SeriesAssert.ValuesEqual(expected, view, tolerance: 1), "missing at index 2. Expected 100. Actual absent.");
        Assert.Throws<ArgumentOutOfRangeException>(() => SeriesAssert.ValuesEqual(
            new ReadOnlyProjection<double>(expected, forbidReads: true), view, double.NaN));
    }

    [Fact]
    public void CalendarCheckComparesZoneVersionAndProviderButNotObservations()
    {
        var utc = Create<int>();
        var berlin = Create<int>(zone: Berlin);
        var otherBerlin = Create<int>(zone: Berlin, profile: TimeSeriesProfile.Balanced);
        utc[At(0)] = 1;
        otherBerlin[At(3)] = 9;

        SeriesAssert.CalendarEqual(utc, Create<int>(Granularity.Day));
        SeriesAssert.CalendarEqual(utc, Create<int>(zone: Zone.Utc));
        new ReadOnlyProjection<int>(Create<int>(zone: UtcAlias), forbidReads: true).Should().HaveSameCalendarAs(utc);
        SeriesAssert.CalendarEqual(berlin, new ReadOnlyProjection<int>(otherBerlin, forbidReads: true));
        Fails(() => SeriesAssert.CalendarEqual(utc, berlin), "Time series calendar mismatch",
            "Expected UTC", "Actual Europe/Berlin");
        var otherVersion = new ReadOnlyProjection<int>(otherBerlin, version: "{context}", forbidReads: true);
        var failure = Fails(() => SeriesAssert.CalendarEqual(berlin, otherVersion),
            "Time series calendar mismatch", "version {context}");
        Fails(() => SeriesAssert.CalendarEqual(berlin, new ReadOnlyProjection<int>(otherBerlin, zoneHidden: true)),
            "Time series calendar mismatch", "rules unavailable");
        using var scope = new AssertionScope();
        otherVersion.Should().HaveSameCalendarAs(berlin);
        Assert.Equal(failure.Message, Assert.Single(scope.Discard()));
    }

    [Fact]
    public void ObservationEqualityAndCalendarIdentityAreIndependent()
    {
        var utc = Create<int>();
        var berlin = Create<int>(zone: Berlin);
        utc[At(0)] = 1;
        berlin[At(0)] = 1;

        SeriesAssert.Equal(utc, berlin);
        Fails(() => SeriesAssert.CalendarEqual(utc, berlin), "calendar mismatch");
    }

    private sealed class ReadOnlyProjection<T>(
#if NODATIME
        IReadOnlyNodaTimeSeries<T> series, bool forbidReads = false, string? version = null, bool zoneHidden = false)
        : IReadOnlyNodaTimeSeries<T>
#else
        IReadOnlyTimeSeries<T> series, bool forbidReads = false, string? version = null, bool zoneHidden = false)
        : IReadOnlyTimeSeries<T>
#endif
        where T : struct, INumber<T>
    {
        public Granularity Granularity => series.Granularity;
        public TimeSeriesProfile Profile => series.Profile;
        public Zone? TimeZone => zoneHidden ? null : series.TimeZone;
        public string CalendarId => series.CalendarId;
        public string? CalendarVersion => version ?? series.CalendarVersion;
        public int Count => series.Count;
        public Stamp MinDate => series.MinDate;
        public Stamp MaxDate => series.MaxDate;
        public T this[Stamp timestamp] => series[timestamp];

        public bool TryGetValue(Stamp timestamp, out T value)
        {
            if (forbidReads)
                throw new InvalidOperationException("Invalid inputs must be rejected before lookups.");
            return series.TryGetValue(timestamp, out value);
        }

#if NODATIME
        public IEnumerable<NodaTimeSeriesPoint<T>> GetUtcPoints() =>
#else
        public IEnumerable<TimeSeriesPoint<T>> GetUtcPoints() =>
#endif
            forbidReads ? throw new InvalidOperationException("Invalid inputs must be rejected before enumeration.") : series.GetUtcPoints();
    }

    private static TimeSeriesAssertionException Fails(Action assertion, params string[] fragments)
    {
        var failure = Assert.Throws<TimeSeriesAssertionException>(assertion);
        foreach (var fragment in fragments)
            Assert.Contains(fragment, failure.Message);
        return failure;
    }
}
