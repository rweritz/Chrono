using FluentAssertions;
using NodaTime;

namespace Chrono.TimeSeries.NodaTime.Test;

public class NodaStepwiseTimeSeriesTest
{
    private static readonly Instant _start = Instant.FromUtc(1960, 1, 1, 0, 0);
    private static readonly Duration _hour = Duration.FromHours(1);

    [Fact]
    public void LiveViewsAndCopies_ShouldPreserveTheRangeAndClearValueInBothDirections()
    {
        var native = new StepwiseTimeSeries<int>(Granularity.Hour, _start.ToDateTimeOffset(),
            (_start + _hour).ToDateTimeOffset(), 3, AlignMode.Truncate);
        var noda = native.AsNodaTimeSeries();
        noda[_start] = 5;
        var nativeCopy = noda.ToDateTimeOffsetSeries();
        var nodaCopy = native.ToNodaTimeSeries();
        noda.SetSegment(_start - Duration.FromHours(5000), _start, 4);
        native[_start.ToDateTimeOffset().AddHours(2)] = 6;
        noda.LogicalSlotCount.Should().Be(5003);
        noda.LogicalRangeStart.Should().Be(_start - Duration.FromHours(5000));
        noda.LogicalRangeEnd.Should().Be(_start + _hour * 2);
        noda.GetChangePoints().Select(p => p.Value).Should().Equal(4, 5, 3, 6);
        noda[_start + Duration.FromSeconds(1)].Should().Be(5);
        noda.AsDateTimeOffsetSeries().Should().BeSameAs(native);
        nativeCopy.Count.Should().Be(2);
        nodaCopy.Count.Should().Be(2);
        nativeCopy.Clear();
        nativeCopy[nativeCopy.MinDate].Should().Be(3);
        nodaCopy[_start].Should().Be(5);
        nodaCopy.Clear();
        nodaCopy[_start].Should().Be(3);
        native[nativeCopy.MinDate].Should().Be(5);
        noda.Clear();
        native.GetRuns().Should().Equal(new TimeSeriesRun<int>(native.MinDate, native.MaxDate.AddHours(1), 3));
    }

    [Fact]
    public void ReadOnlyViews_ShouldPreserveAccessAcrossRoundTripsAndRangeChanges()
    {
        var noda = new NodaStepwiseTimeSeries<int>(Granularity.Hour, _start, _start, 7);
        IReadOnlyNodaStepwiseTimeSeries<int> readOnly = noda;
        var nativeView = readOnly.AsDateTimeOffsetSeries();
        var nodaView = nativeView.AsNodaTimeSeries();
        nativeView.Should().NotBeOfType<StepwiseTimeSeries<int>>();
        nodaView.Should().NotBeOfType<NodaStepwiseTimeSeries<int>>();
        IReadOnlyNodaTimeSeries<int> generalView = noda;
        var roundTrip = generalView.AsDateTimeOffsetSeries().AsNodaTimeSeries();
        roundTrip.Should().BeAssignableTo<IReadOnlyNodaStepwiseTimeSeries<int>>();
        roundTrip.Should().NotBeOfType<NodaStepwiseTimeSeries<int>>();
        noda[_start - _hour] = 1;
        nativeView.LogicalRangeStart.Should().Be((_start - _hour).ToDateTimeOffset());
        nodaView.GetChangePoints().Select(p => p.Value).Should().Equal(1, 7);
        roundTrip.Count.Should().Be(2);
        var copy = nativeView.ToNodaTimeSeries();
        copy[_start] = 9;
        roundTrip[_start].Should().Be(7);
    }

    [Fact]
    public void PrecisionLoss_ShouldFailBeforeAnyMutation_EvenWithTruncation()
    {
        var series = new NodaStepwiseTimeSeries<int>(Granularity.Hour, _start, _start + _hour, 2, AlignMode.Truncate);
        var invalid = _start + Duration.FromNanoseconds(1);
        var range = () => new NodaStepwiseTimeSeries<int>(Granularity.Hour, Instant.MinValue, _start, 1);
        var lookup = () => series.TryGetValue(invalid, out _);
        var set = () => series.Set(invalid, 8);
        var segment = () => series.SetSegment(_start, invalid + _hour, 9);
        range.Should().Throw<ArgumentOutOfRangeException>();
        lookup.Should().Throw<ArgumentOutOfRangeException>();
        set.Should().Throw<ArgumentOutOfRangeException>();
        segment.Should().Throw<ArgumentOutOfRangeException>();
        series.Select(p => p.Value).Should().Equal(2, 2);
    }

    [Fact]
    public void MixedArithmetic_ShouldRespectOperandOrderMissingPoliciesAndSpecialization()
    {
        var bounded = new NodaStepwiseTimeSeries<int>(Granularity.Hour, _start, _start + _hour * 2, 2);
        var sparse = NodaTimeSeries<int>.Create(Granularity.Hour);
        sparse[_start] = 4;
        sparse[_start + _hour * 2] = 6;
        NodaTimeSeries<int> mixed = sparse / bounded;
        mixed.Select(p => p.Value).Should().Equal(2, 3);
        (bounded - sparse).Select(p => p.Value).Should().Equal(-2, -4);
        NodaStepwiseTimeSeries<int>.TryCreate(mixed, out _).Should().BeFalse();
        var union = NodaTimeSeriesMath.Add(sparse, bounded, MissingValuePolicy.UnionWithZero);
        NodaStepwiseTimeSeries<int>.TryCreate(union, out var copy).Should().BeTrue();
        union.Clear();
        (copy! * bounded - 1).Select(p => p.Value).Should().Equal(11, 3, 15);
        var missing = () => NodaTimeSeriesMath.Add(sparse, bounded, MissingValuePolicy.Throw);
        missing.Should().Throw<InvalidOperationException>();
    }

    [Theory]
    [InlineData(3, 28, 23, 92)]
    [InlineData(10, 24, 22, 100)]
    public void Berlin_ShouldCountQuarterHours_AndReuseZonedPlanThroughBothViews(int month, int day, int hour, int slots)
    {
        var zone = DateTimeZoneProviders.Tzdb["Europe/Berlin"];
        var first = Instant.FromUtc(2026, month, day, hour, 0);
        var last = first + Duration.FromMinutes(15 * (slots - 1));
        var series = new NodaStepwiseTimeSeries<double>(Granularity.QuaterHour, first, last, 1);
        var plan = series.CreateAggregationPlan(Granularity.Day, zone);
        var count = series.Count(plan);
        count[first].Should().Be(slots);
        count.CalendarVersion.Should().Be(DateTimeZoneProviders.Tzdb.VersionId);
        series.AsDateTimeOffsetSeries().Count(plan)[first.ToDateTimeOffset()].Should().Be(slots);
        series.Sum(Granularity.Day, zone)[first].Should().Be(slots);
        series[first + _hour] = 3;
        series.Sum(plan)[first].Should().Be(slots + 2);
        series.Min(plan)[first].Should().Be(1);
        series.Max(plan)[first].Should().Be(3);
        series.Average(plan)[first].Should().Be((slots + 2.0) / slots);
        series.Aggregate<double, double, SumAggregator<double>>(plan)[first].Should().Be(slots + 2);
        var ambiguous = () => series.Resample(plan);
        ambiguous.Should().Throw<InvalidOperationException>();
    }

    [Theory]
    [InlineData(3, 2, 28, 23, 743)]
    [InlineData(10, 9, 30, 22, 745)]
    public void ZonedDailyCoverage_ShouldKeepItsCalendarAcrossArithmeticAndSnapshots(
        int month, int startMonth, int startDay, int hour, int hours)
    {
        var zone = DateTimeZoneProviders.Tzdb["Europe/Berlin"];
        var first = Instant.FromUtc(2026, startMonth, startDay, hour, 0);
        var last = first + Duration.FromHours(hours - 1);
        var series = new NodaStepwiseTimeSeries<long>(Granularity.Hour, first, last, 1);
        var daily = series.Sum(Granularity.Day, zone);
        daily.LogicalSlotCount.Should().Be(31);
        daily.LogicalRangeEnd.InZone(zone).Month.Should().Be(month);
        (daily + daily).Sum(Granularity.Month)[first].Should().Be(2 * hours);
        var copy = daily.ToDateTimeOffsetSeries();
        var copiedBack = copy.ToNodaTimeSeries();
        daily.Clear();
        copy.CalendarVersion.Should().Be(DateTimeZoneProviders.Tzdb.VersionId);
        copy.Sum(Granularity.Month)[first.ToDateTimeOffset()].Should().Be(hours);
        copiedBack.Sum(Granularity.Month)[first].Should().Be(hours);
        daily.Sum(Granularity.Month)[first].Should().Be(31 * 24);
    }

    [Fact]
    public void RollbackAcrossMidnight_ShouldUseTheEarliestMidnightForAPartialFirstDay()
    {
        var zone = DateTimeZoneProviders.Tzdb["America/St_Johns"];
        // At 00:01 the clock rolled back to 23:01 on the previous date.
        // The first point is after the earliest midnight, despite its civil date.
        var first = Instant.FromUtc(2009, 11, 1, 2, 45);
        var series = new NodaStepwiseTimeSeries<int>(Granularity.QuaterHour, first, first + _hour, 1);
        var plan = series.CreateAggregationPlan(Granularity.Day, zone);
        series.Sum(plan).Single().Should().Be(new NodaTimeSeriesPoint<int>(Instant.FromUtc(2009, 11, 1, 2, 30), 5));
    }

    [Fact]
    public void SkippedDate_ShouldNotBreakCoverage_OrRequireAFictitiousSlot()
    {
        var zone = DateTimeZoneProviders.Tzdb["Pacific/Apia"];
        var first = Instant.FromUtc(2011, 12, 29, 10, 0);
        var series = new NodaStepwiseTimeSeries<int>(Granularity.Hour, first, first + _hour * 47, 1);
        var daily = series.Count(Granularity.Day, zone);
        daily.Count.Should().Be(2);
        daily.Select(p => p.Timestamp.InZone(zone).Day).Should().Equal(29, 31);
        daily.GetRuns().Should().Equal(new NodaTimeSeriesRun<int>(first, first + _hour * 48, 24));
        daily.Sum(Granularity.Month).Single().Value.Should().Be(48);
        daily[first + _hour * 48] = 5;
        daily.LogicalSlotCount.Should().Be(3);
    }
}
