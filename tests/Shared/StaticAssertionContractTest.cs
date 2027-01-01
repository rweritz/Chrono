using System.Globalization;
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
#else
using SeriesAssert = Aion.Assertions.TimeSeriesAssert;
using Stamp = System.DateTimeOffset;
#endif

namespace Aion.Contracts;

public sealed class StaticAssertionContractTest
{
#if NODATIME
    private static NodaTimeSeries<T> Create<T>() where T : struct, INumber<T> =>
        NodaTimeSeries<T>.Create(Granularity.Hour);
    private static Stamp At(int hour) => Instant.FromDateTimeOffset(DateTimeOffset.UnixEpoch.AddHours(hour));
#else
    private static TimeSeries<T> Create<T>() where T : struct, INumber<T> =>
        TimeSeries<T>.Create(Granularity.Hour);
    private static Stamp At(int hour) => DateTimeOffset.UnixEpoch.AddHours(hour);
#endif

    [Fact]
    public void ExactAndTolerantLookupsDistinguishStoredZeroFromAbsence()
    {
        var series = Create<decimal>();
        series[At(0)] = 0m;
        series[At(2)] = -1.25m;
        var view = new ReadOnlyProjection<decimal>(series);

        SeriesAssert.ValueAt(series, At(0), expectedValue: 0m);
        SeriesAssert.ValueAtCloseTo(view, At(2), expectedValue: -1.5m, tolerance: 0.25m);
        SeriesAssert.HasNoValueAt(view, At(1));

        Fails(() => SeriesAssert.ValueAt(view, At(1), 0m), "missing value", "Expected 0", "Actual absent");
        Fails(() => SeriesAssert.HasNoValueAt(view, At(0)), "Expected absent", "Actual 0");
        Fails(() => SeriesAssert.ValueAt(view, At(2), 1m), "value mismatch", "Expected 1", "Actual -1.25");
        Fails(() => SeriesAssert.ValueAtCloseTo(view, At(2), -1.5m, 0.24m), "Difference 0.25", "Tolerance 0.24");
    }

    [Fact]
    public void MetadataChecksReportPresentBoundsAndExplicitlyRejectEmptyEndpoints()
    {
        var series = Create<int>();
        var view = new ReadOnlyProjection<int>(series);
        SeriesAssert.IsEmpty(view);
        SeriesAssert.HasCount(view, 0);
        SeriesAssert.HasGranularity(view, Granularity.Hour);
        Fails(() => SeriesAssert.HasMinDate(view, At(0)), "minimum date mismatch", "Actual absent");
        Fails(() => SeriesAssert.HasMaxDate(view, At(0)), "maximum date mismatch", "Actual absent");
        Fails(() => SeriesAssert.HasDateRange(view, At(0), At(1)), "date range mismatch", "Actual absent");

        series[At(2)] = 0;
        series[At(4)] = 5;

        SeriesAssert.HasCount(view, 2);
        SeriesAssert.HasMinDate(view, At(2));
        SeriesAssert.HasMaxDate(view, At(4));
        SeriesAssert.HasDateRange(view, At(2), At(4));
        Fails(() => SeriesAssert.IsEmpty(view), "Expected 0", "Actual 2");
        Fails(() => SeriesAssert.HasCount(view, 3), "count mismatch", "Expected 3", "Actual 2");
        Fails(() => SeriesAssert.HasGranularity(view, Granularity.Day), "Expected Day", "Actual Hour");
        Fails(() => SeriesAssert.HasMinDate(view, At(1)), "minimum date mismatch", "Expected", "Actual");
        Fails(() => SeriesAssert.HasMaxDate(view, At(3)), "maximum date mismatch", "Expected", "Actual");
        Fails(() => SeriesAssert.HasDateRange(view, At(2), At(5)), "date range mismatch", "Expected", "Actual");
    }

    [Fact]
    public void FluentFoundationChecksUseTheStaticDiagnosticsForEachObservationFamily()
    {
        var series = Create<int>();
        series.Should().BeEmpty();
        var view = new ReadOnlyProjection<int>(series);
        using var scope = new AssertionScope();
        view.Should().HaveMinDate(At(0)).And.HaveMaxDate(At(1));
        Assert.Equal(
            [Assert.Throws<TimeSeriesAssertionException>(() => SeriesAssert.HasMinDate(view, At(0))).Message,
             Assert.Throws<TimeSeriesAssertionException>(() => SeriesAssert.HasMaxDate(view, At(1))).Message],
            scope.Discard());

        series[At(0)] = 1;
        series[At(1)] = 3;
        view.Should().HaveDateRange(At(0), At(1)).And.HaveChangePointCount(At(0), At(1), 2)
            .And.ContainValueAt(At(0), 1).And.HaveNoValueAt(At(2))
            .And.HaveMinCloseTo(1, 0).And.HaveMaxCloseTo(3, 0).And.HaveMeanCloseTo(2, 0)
            .And.BeNondecreasing().And.HaveAllValuesPositive().And.HaveAllValuesFinite();

        view.Should().HaveChangePointCount(At(0), At(1), 1).And.HaveNoValueAt(At(0))
            .And.HaveMeanCloseTo(3, 0).And.BeNonincreasing();
        Assert.Equal(
            [Assert.Throws<TimeSeriesAssertionException>(() => SeriesAssert.HasChangePointCount(view, At(0), At(1), 1)).Message,
             Assert.Throws<TimeSeriesAssertionException>(() => SeriesAssert.HasNoValueAt(view, At(0))).Message,
             Assert.Throws<TimeSeriesAssertionException>(() => SeriesAssert.MeanCloseTo(view, 3, 0)).Message,
             Assert.Throws<TimeSeriesAssertionException>(() => SeriesAssert.IsNonincreasing(view)).Message],
            scope.Discard());
    }

    [Fact]
    public void SummariesUsePresentValuesAndAionIntegerDivision()
    {
        var series = Create<int>();
        var view = new ReadOnlyProjection<int>(series);
        SeriesAssert.SumCloseTo(view, 0, 0);
        Fails(() => SeriesAssert.MinCloseTo(view, 0, 0), "minimum mismatch", "Actual absent");
        Fails(() => SeriesAssert.MaxCloseTo(view, 0, 0), "maximum mismatch", "Actual absent");
        Fails(() => SeriesAssert.MeanCloseTo(view, 0, 0), "mean mismatch", "Actual absent");

        series[At(0)] = -5;
        series[At(2)] = 0;
        series[At(3)] = 0;
        SeriesAssert.SumCloseTo(view, -5, 0);
        SeriesAssert.MinCloseTo(view, -4, 1);
        SeriesAssert.MaxCloseTo(view, 0, 0);
        SeriesAssert.MeanCloseTo(view, -1, 0);

        Fails(() => SeriesAssert.SumCloseTo(view, -3, 1), "sum mismatch", "Actual -5", "Tolerance 1");
        Fails(() => SeriesAssert.MinCloseTo(view, -3, 1), "minimum mismatch", "Actual -5");
        Fails(() => SeriesAssert.MaxCloseTo(view, 1, 0), "maximum mismatch", "Actual 0");
        Fails(() => SeriesAssert.MeanCloseTo(view, -2, 0), "mean mismatch", "Actual -1");
    }

    [Fact]
    public void UniversalPredicatesUsePresentValuesAndAllowEqualNeighbors()
    {
        var series = Create<double>();
        var view = new ReadOnlyProjection<double>(series);
        SeriesAssert.AllValuesInRange(view, min: 1, max: 1);
        SeriesAssert.AllValuesGreaterThan(view, threshold: 1);
        SeriesAssert.AllValuesPositive(view);
        SeriesAssert.AllValuesFinite(view);
        SeriesAssert.IsNondecreasing(view);
        SeriesAssert.IsNonincreasing(view);

        series[At(0)] = 1;
        SeriesAssert.IsNondecreasing(view);
        SeriesAssert.IsNonincreasing(view);
        series[At(2)] = 1;
        series[At(3)] = 2;
        SeriesAssert.AllValuesInRange(view, min: 1, max: 2);
        SeriesAssert.AllValuesGreaterThan(view, threshold: 0);
        SeriesAssert.AllValuesPositive(view);
        SeriesAssert.AllValuesFinite(view);
        SeriesAssert.IsNondecreasing(view);
        Fails(() => SeriesAssert.IsNonincreasing(view), "Expected <= 1", "Actual 2");
        Fails(() => SeriesAssert.AllValuesInRange(view, 0, 1), "Actual 2", "Range [0, 1]");
        Fails(() => SeriesAssert.AllValuesGreaterThan(view, 1), "Threshold 1", "Actual 1");

        series[At(0)] = 3;
        series[At(2)] = 2;
        series[At(3)] = 0;
        SeriesAssert.IsNonincreasing(view);
        Fails(() => SeriesAssert.IsNondecreasing(view), "Expected >= 3", "Actual 2");
        Fails(() => SeriesAssert.AllValuesPositive(view), "Threshold 0", "Actual 0");

        series[At(4)] = double.PositiveInfinity;
        Fails(() => SeriesAssert.AllValuesFinite(view), "Expected finite", "Actual Infinity");
        series[At(4)] = double.NaN;
        Fails(() => SeriesAssert.AllValuesInRange(view, 0, 3), "Actual NaN");
    }

    [Fact]
    public void BoundedChangePointsIncludeChangesAtTheLastObservation()
    {
        var series = Create<int>();
        var view = new ReadOnlyProjection<int>(series);
        Fails(() => SeriesAssert.HasChangePointCount(view, At(0), At(0), 1), "Actual absent");
        series[At(0)] = 0;
        SeriesAssert.HasChangePointCount(view, At(0), At(0), 1);

        series[At(1)] = 0;
        series[At(2)] = 4;
        series[At(3)] = 4;
        SeriesAssert.HasChangePointCount(view, At(0), At(3), 2);
        series[At(3)] = -1;
        SeriesAssert.HasChangePointCount(view, At(0), At(3), 3);

        Fails(() => SeriesAssert.HasChangePointCount(view, At(0), At(3), 2),
            "change-point count mismatch", "Expected 2", "Actual 3");
        Fails(() => SeriesAssert.HasChangePointCount(view, At(-1), At(3), 3), "date range mismatch");
        Fails(() => SeriesAssert.HasChangePointCount(view, At(0), At(4), 3), "date range mismatch");
    }

    [Fact]
    public void BoundedChangePointsStartANewRunAfterAGap()
    {
        var series = Create<int>();
        series[At(0)] = 5;
        series[At(1)] = 5;
        series[At(3)] = 5;

        SeriesAssert.HasChangePointCount(series, At(0), At(3), 2);
        SeriesAssert.HasChangePointCount(new ReadOnlyProjection<int>(series), At(0), At(3), 2);
        Fails(() => SeriesAssert.HasChangePointCount(series, At(0), At(3), 1),
            "change-point count mismatch", "Expected 1", "Actual 2");
    }

    [Fact]
    public void BoundedChangePointsPreserveDistinctStoredRepresentations()
    {
        var series = Create<double>();
        series[At(0)] = 0d;
        series[At(1)] = -0d;

        SeriesAssert.HasChangePointCount(new ReadOnlyProjection<double>(series), At(0), At(1), 2);
    }

    [Fact]
    public void InvalidExpectationsThrowArgumentExceptionsBeforeReadingObservations()
    {
        var view = new ReadOnlyProjection<double>(Create<double>(), forbidReads: true);
        Assert.Throws<ArgumentNullException>(() => SeriesAssert.HasCount<int>(null!, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => SeriesAssert.HasCount(view, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => SeriesAssert.HasGranularity(view, (Granularity)100));
        Assert.Throws<ArgumentException>(() => SeriesAssert.HasDateRange(view, At(2), At(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => SeriesAssert.HasChangePointCount(view, At(0), At(1), -1));
        Assert.Throws<ArgumentException>(() => SeriesAssert.HasChangePointCount(view, At(2), At(1), 1));
        Assert.Throws<ArgumentException>(() => SeriesAssert.AllValuesInRange(view, 2, 1));
        Assert.Throws<ArgumentException>(() => SeriesAssert.AllValuesInRange(view, 0, double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => SeriesAssert.AllValuesGreaterThan(view, double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => SeriesAssert.ValueAtCloseTo(view, At(0), 0, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => SeriesAssert.SumCloseTo(view, 0, double.PositiveInfinity));
        Assert.Throws<ArgumentOutOfRangeException>(() => SeriesAssert.MeanCloseTo(view, 0, double.NaN));
    }

    [Fact]
    public void DiagnosticsUseInvariantValuesAndAnUnambiguousInstant()
    {
        var series = Create<decimal>();
        series[At(2)] = 1.25m;
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
#if NODATIME
            const string timestamp = "1970-01-01T02:00:00Z";
#else
            const string timestamp = "1970-01-01T02:00:00.0000000+00:00";
#endif
            Fails(() => SeriesAssert.ValueAtCloseTo(series, At(2), 1.75m, 0.1m),
                timestamp, "Expected 1.75", "Actual 1.25", "Difference 0.50", "Tolerance 0.1");
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Fact]
    public void TolerantLookupDoesNotOverflowForOppositeIntegerExtremes()
    {
        var series = Create<int>();
        series[At(0)] = int.MaxValue;
        Fails(() => SeriesAssert.ValueAtCloseTo(series, At(0), int.MinValue, int.MaxValue),
            "Expected -2147483648", "Actual 2147483647", "Tolerance 2147483647");
    }

#if NODATIME
    [Fact]
    public void LookupsDistinguishTwoInstantsInTheRepeatedLocalHour()
    {
        var berlin = DateTimeZoneProviders.Tzdb["Europe/Berlin"];
        var first = Instant.FromUtc(2026, 10, 25, 0, 0);
        var second = Instant.FromUtc(2026, 10, 25, 1, 0);
        var series = NodaTimeSeries<int>.Create(Granularity.Hour, timeZone: berlin);
        series[first] = 0;
        series[second] = 7;
        var view = new ReadOnlyProjection<int>(series);

        SeriesAssert.ValueAt(view, first, 0);
        SeriesAssert.ValueAt(view, second, 7);
        SeriesAssert.HasDateRange(view, first, second);
        Fails(() => SeriesAssert.ValueAt(view, second, 0), "2026-10-25T01:00:00Z", "Actual 7");
    }

    [Fact]
    public void ChangePointCountsWorkWhenTheNativeProjectionCannotRepresentTheLocalOffset()
    {
        var zone = DateTimeZone.ForOffset(Offset.FromSeconds(871));
        var start = NodaConstants.UnixEpoch - Duration.FromSeconds(871);
        var end = start + Duration.FromDays(2);
        var series = NodaTimeSeries<int>.Create(Granularity.Day, timeZone: zone);
        series.SetSegment(start, end, 2);
        series[end] = 4;
        var native = series.AsDateTimeOffsetSeries();

        SeriesAssert.HasChangePointCount(series, start, end, 2);
        TimeSeriesAssert.HasChangePointCount(native, start.ToDateTimeOffset(), end.ToDateTimeOffset(), 2);
        Fails(() => TimeSeriesAssert.HasChangePointCount(native, start.ToDateTimeOffset(), end.ToDateTimeOffset(), 3),
            "change-point count mismatch", "Expected 3", "Actual 2");
    }
#endif

    private sealed class ReadOnlyProjection<T>(
#if NODATIME
        IReadOnlyNodaTimeSeries<T> series, bool forbidReads = false) : IReadOnlyNodaTimeSeries<T>
#else
        IReadOnlyTimeSeries<T> series, bool forbidReads = false) : IReadOnlyTimeSeries<T>
#endif
        where T : struct, INumber<T>
    {
        public int Count => series.Count;
        public Granularity Granularity => series.Granularity;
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

    private static void Fails(Action assertion, params string[] fragments)
    {
        var failure = Assert.Throws<TimeSeriesAssertionException>(assertion);
        foreach (var fragment in fragments)
            Assert.Contains(fragment, failure.Message);
    }
}
