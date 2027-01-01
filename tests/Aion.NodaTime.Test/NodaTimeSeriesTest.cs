using FluentAssertions;
using NodaTime;
using NodaTime.TimeZones;

namespace Aion.NodaTime.Test;

public class NodaTimeSeriesTest
{
    private static readonly Instant _epoch = NodaConstants.UnixEpoch;
    private static readonly Duration _hour = Duration.FromHours(1);

    [Fact]
    public void Irregular_ExactTicksRoundTripAcrossBothEpochsAndRangeLimits()
    {
        var instants = new[]
        {
            NodaConstants.BclEpoch, NodaConstants.BclEpoch.PlusTicks(1),
            Instant.FromUtc(1582, 10, 4, 12, 0), _epoch.PlusTicks(-1), _epoch,
            _epoch.PlusTicks(1), Instant.MaxValue.PlusNanoseconds(-99)
        };
        var series = NodaTimeSeries<int>.CreateIrregular();
        for (int i = instants.Length - 1; i >= 0; i--)
            series[instants[i]] = i;

        series.MinDate.Should().Be(NodaConstants.BclEpoch);
        series.MaxDate.Should().Be(Instant.MaxValue.PlusNanoseconds(-99));
        series.GetUtcPoints().Should().Equal(instants.Select((at, i) => new NodaTimeSeriesPoint<int>(at, i)));
        var native = series.ToDateTimeOffsetSeries();
        native.MinDate.Should().Be(DateTimeOffset.MinValue);
        native.MaxDate.Should().Be(DateTimeOffset.MaxValue);
        native[DateTimeOffset.UnixEpoch.AddTicks(-1)].Should().Be(3);
        native.ToNodaTimeSeries().GetUtcPoints().Should().Equal(series.GetUtcPoints());
    }

    [Fact]
    public void AllTimestampInputs_RejectSubTickAndOutOfRangeBeforeMutation()
    {
        var series = NodaTimeSeries<int>.Create(Granularity.Hour);
        series[_epoch] = 8;
        var irregular = NodaTimeSeries<int>.CreateIrregular();
        foreach (var invalid in new[]
        {
            Instant.MinValue, NodaConstants.BclEpoch.PlusTicks(-1), _epoch.PlusNanoseconds(-1),
            _epoch.PlusNanoseconds(1), _epoch.PlusNanoseconds(99), (_epoch + _hour).PlusNanoseconds(1),
            Instant.MaxValue
        })
        {
            FluentActions.Invoking(() => invalid.FloorTo(Granularity.Hour)).Should().Throw<ArgumentOutOfRangeException>();
            FluentActions.Invoking(() => InstantExtensions.IsAligned(invalid, Granularity.NonStandard))
                .Should().Throw<ArgumentOutOfRangeException>();
            FluentActions.Invoking(() => InstantExtensions.AddIntervals(invalid, Granularity.Hour))
                .Should().Throw<ArgumentOutOfRangeException>();
            FluentActions.Invoking(() => irregular.Set(invalid, 6)).Should().Throw<ArgumentOutOfRangeException>();
            FluentActions.Invoking(() => series[invalid] = 6).Should().Throw<ArgumentOutOfRangeException>();
            FluentActions.Invoking(() => series[invalid]).Should().Throw<ArgumentOutOfRangeException>();
            FluentActions.Invoking(() => series.TryGetValue(invalid, out _)).Should().Throw<ArgumentOutOfRangeException>();
            FluentActions.Invoking(() => series.Remove(invalid)).Should().Throw<ArgumentOutOfRangeException>();
            FluentActions.Invoking(() => series.RemoveSegment(_epoch, invalid)).Should().Throw<ArgumentOutOfRangeException>();
            FluentActions.Invoking(() => series.SetSegment(invalid, _epoch + _hour, 9)).Should().Throw<ArgumentOutOfRangeException>();
            FluentActions.Invoking(() => series.SetSegment(_epoch, invalid, 9)).Should().Throw<ArgumentOutOfRangeException>();
        }
        series.GetUtcPoints().Should().Equal(new NodaTimeSeriesPoint<int>(_epoch, 8));
        irregular.Count.Should().Be(0);
    }

    [Theory]
    [InlineData(TimeSeriesProfile.Performance)]
    [InlineData(TimeSeriesProfile.Balanced)]
    [InlineData(TimeSeriesProfile.MemoryEfficient)]
    public void SegmentWritesAndRemovals_PreserveGapsAndRunBoundaries(TimeSeriesProfile profile)
    {
        var series = NodaTimeSeries<int>.Create(Granularity.Hour, profile);
        series.SetSegment(_epoch - _hour, _epoch + _hour * 4, 0);
        series.RemoveSegment(_epoch, _epoch + _hour);
        series[_epoch + _hour * 3] = 4;
        series.Optimize();
        series.TryGetValue(_epoch, out _).Should().BeFalse();
        series.TryGetValue(_epoch - _hour, out var zero).Should().BeTrue();
        zero.Should().Be(0);
        series.GetRuns().Should().Equal(
            new NodaTimeSeriesRun<int>(_epoch - _hour, _epoch, 0),
            new NodaTimeSeriesRun<int>(_epoch + _hour, _epoch + _hour * 3, 0),
            new NodaTimeSeriesRun<int>(_epoch + _hour * 3, _epoch + _hour * 4, 4));
        series.Count.Should().Be(4);
        series.GetStatistics().BufferBytes.Should().BePositive();
        FluentActions.Invoking(() => series.Set(_epoch.PlusTicks(1), 1)).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Arithmetic_UsesNumericTypeAndExplicitMissingValuePolicy()
    {
        var left = NodaTimeSeries<decimal>.Create(Granularity.Hour);
        var right = NodaTimeSeries<decimal>.Create(Granularity.Hour, TimeSeriesProfile.MemoryEfficient);
        left[_epoch - _hour] = 1m;
        left[_epoch] = 3.75m;
        right[_epoch] = 1.5m;
        right[_epoch + _hour] = -2m;

        (left + right).GetUtcPoints().Should().Equal(new NodaTimeSeriesPoint<decimal>(_epoch, 5.25m));
        (left - right)[_epoch].Should().Be(2.25m);
        (left * right)[_epoch].Should().Be(5.625m);
        (left / right)[_epoch].Should().Be(2.5m);
        (left / right).Profile.Should().Be(TimeSeriesProfile.MemoryEfficient);
        (((left + 1m) * 2m - 1m) / 2m)[_epoch].Should().Be(4.25m);
        NodaTimeSeriesMath.Subtract(left, right, MissingValuePolicy.UnionWithZero)
            .GetUtcPoints().Select(point => point.Value).Should().Equal(1m, 2.25m, 2m);
        FluentActions.Invoking(() => NodaTimeSeriesMath.Add(left, right, MissingValuePolicy.Throw))
            .Should().Throw<InvalidOperationException>();
        left[_epoch].Should().Be(3.75m);
    }

    [Fact]
    public void UtcAggregation_HandlesMondayAndLastRepresentableDate()
    {
        var series = NodaTimeSeries<int>.CreateIrregular();
        series[Instant.FromUtc(1969, 12, 28, 23, 59)] = 2;
        series[Instant.FromUtc(1969, 12, 29, 0, 0)] = 3;
        series[_epoch] = 4;
        series[Instant.MaxValue.PlusNanoseconds(-99)] = 5;
        series.Sum(Granularity.Week).GetUtcPoints().Should().Equal(
            new NodaTimeSeriesPoint<int>(Instant.FromUtc(1969, 12, 22, 0, 0), 2),
            new NodaTimeSeriesPoint<int>(Instant.FromUtc(1969, 12, 29, 0, 0), 7),
            new NodaTimeSeriesPoint<int>(Instant.FromUtc(9999, 12, 27, 0, 0), 5));
        series.Sum(Granularity.Day).GetRuns().Last().EndExclusive.Should().BeNull();
    }

    [Fact]
    public void FinalHalfDay_OmitsAnOutOfRangeSuccessor()
    {
        var source = NodaTimeSeries<int>.CreateIrregular();
        source[Instant.MaxValue.PlusNanoseconds(-99)] = 1;
        var result = source.Sum(Granularity.HalfDay, DateTimeZone.ForOffset(Offset.FromHours(-12)));
        result.GetRuns().Should().Equal(new NodaTimeSeriesRun<int>(Instant.FromUtc(9999, 12, 31, 12, 0), null, 1));
    }

    [Fact]
    public void TzdbProvenance_RejectsUnrelatedRulesWithAnIdenticalName()
    {
        var berlin = DateTimeZoneProviders.Tzdb["Europe/Berlin"];
        var fixedWinter = BclDateTimeZone.FromTimeZoneInfo(
            TimeZoneInfo.CreateCustomTimeZone(berlin.Id, TimeSpan.FromHours(1), "Berlin", "Berlin"));
        var hourly = NodaTimeSeries<int>.Create(Granularity.Hour);
        hourly[Instant.FromUtc(2026, 1, 1, 0, 0)] = 1;
        var real = hourly.Sum(Granularity.Day, berlin);
        var other = hourly.Sum(Granularity.Day, fixedWinter);
        real.MinDate.Should().Be(other.MinDate);
        real.CalendarId.Should().Be(other.CalendarId);
        real.CalendarVersion.Should().Be(DateTimeZoneProviders.Tzdb.VersionId);
        other.CalendarVersion.Should().BeNull();
        var plan = real.CreateAggregationPlan(Granularity.Month);
        plan.CalendarVersion.Should().Be(DateTimeZoneProviders.Tzdb.VersionId);
        FluentActions.Invoking(() => real + other).Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => other.Sum(plan)).Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => real.Sum(Granularity.Month, fixedWinter)).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void EquivalentFixedOffsets_AllowSharedPlansAcrossDistinctInstances()
    {
        var source = NodaTimeSeries<int>.CreateIrregular();
        source[_epoch] = 4;
        var offset = Offset.FromSeconds(871);
        var left = source.Sum(Granularity.Day, DateTimeZone.ForOffset(offset));
        var right = source.Sum(Granularity.Day, DateTimeZone.ForOffset(offset));
        (left + right)[_epoch - Duration.FromSeconds(871)].Should().Be(8);
        var plan = left.CreateAggregationPlan(Granularity.Month);
        right.Sum(plan).GetUtcPoints().Should().Equal(new NodaTimeSeriesPoint<int>(_epoch - Duration.FromSeconds(871), 4));
    }

    [Fact]
    public void PlannedResample_RejectsCollisionsAndPreservesZone()
    {
        var zone = DateTimeZone.ForOffset(Offset.FromHoursAndMinutes(5, 45));
        var input = NodaTimeSeries<int>.CreateIrregular();
        input[_epoch] = 9;
        var expected = Instant.FromUtc(1969, 12, 31, 18, 15);
        var plan = input.CreateAggregationPlan(Granularity.Day, zone);
        input.Resample(plan).GetUtcPoints().Should().Equal(new NodaTimeSeriesPoint<int>(expected, 9));
        input.Resample(Granularity.Day, zone).CalendarId.Should().Be(zone.Id);
        input[_epoch.PlusTicks(1)] = 2;
        FluentActions.Invoking(() => input.Resample(Granularity.Day, zone)).Should().Throw<InvalidOperationException>();
    }
}
