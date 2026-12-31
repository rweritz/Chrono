using Aion.Generation;
using FluentAssertions;
using NodaTime;

namespace Aion.NodaTime.Generation.Test;

public sealed class NodaTimeSeriesGeneratorTest
{
    [Fact]
    public void SeededCompositeWithGapsMatchesNativeObservationsAcrossProfiles()
    {
        var epoch = DateTimeOffset.UnixEpoch;
        var instant = Instant.FromUnixTimeTicks(0);
        var native = TimeSeriesGenerator.Composite(
            TimeSeriesGenerator.For<decimal>().WithStart(epoch).WithCount(8).WithSeed(42).RandomWalk(100m, 2m),
            TimeSeriesGenerator.For<decimal>().WithStart(epoch).WithCount(8).Sawtooth(6m, 3),
            (left, right) => left + right);
        var noda = NodaTimeSeriesGenerator.Composite(
            NodaTimeSeriesGenerator.RandomWalk(Granularity.Hour, 100m, 2m).WithStart(instant).WithCount(8)
                .WithSeed(42).WithProfile(TimeSeriesProfile.MemoryEfficient),
            NodaTimeSeriesGenerator.Sawtooth(Granularity.Hour, 6m, 3).WithStart(instant).WithCount(8),
            (left, right) => left + right);

        var nativeSparse = TimeSeriesGenerator.Sparse(native).WithSeed(99).WithGapProbability(0.45)
            .WithGap(epoch.AddHours(2), epoch.AddHours(3));
        var nodaSparse = NodaTimeSeriesGenerator.Sparse(noda).WithSeed(99).WithGapProbability(0.45)
            .WithGap(instant + Duration.FromHours(2), instant + Duration.FromHours(3));

        var series = nodaSparse.Build();
        series.Profile.Should().Be(TimeSeriesProfile.MemoryEfficient);
        series.TimeZone.Should().BeSameAs(DateTimeZone.Utc);
        series.GetPoints().Should().Equal(nativeSparse.Build().GetPoints().Select(p =>
            new NodaTimeSeriesPoint<decimal>(Instant.FromDateTimeOffset(p.Timestamp), p.Value)));
        series.GetPoints().Select(p => p.Timestamp).Should().Equal(
            instant + Duration.FromHours(1), instant + Duration.FromHours(3), instant + Duration.FromHours(4));
        series.Clear();
        nodaSparse.Build().Count.Should().Be(3);
    }

    [Fact]
    public void ExactInstantsSurviveAndSubTickInputsAreRejectedBeforeTheyCanBeRounded()
    {
        var first = Instant.FromUnixTimeTicks(-3);
        var last = Instant.FromUnixTimeTicks(7);
        var zone = DateTimeZoneProviders.Tzdb["Europe/Berlin"];
        var instants = new[] { first, last };
        var builder = NodaTimeSeriesGenerator.Irregular<int>(instants).WithTimeZone(zone).StepFunction(1, 0, 4);
        instants[0] = Instant.FromUnixTimeTicks(0);
        var series = builder.Build();

        series.TimeZone.Should().BeSameAs(zone);
        series.GetPoints().Should().Equal(new NodaTimeSeriesPoint<int>(first, 0), new NodaTimeSeriesPoint<int>(last, 4));
        var subTick = first + Duration.FromNanoseconds(1);
        FluentActions.Invoking(() => NodaTimeSeriesGenerator.Irregular<int>(subTick))
            .Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => NodaTimeSeriesGenerator.For<int>().WithStart(subTick))
            .Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => builder.WithGap(first, subTick)).Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => NodaTimeSeriesGenerator.BoundedStepwise(Granularity.FiveMinutes,
            first, last, 0, (subTick, 2))).Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void DailyGenerationAndCompositionKeepTzdbOffsetsNotRepresentableByDateTimeOffset()
    {
        var zone = DateTimeZoneProviders.Tzdb["Europe/Berlin"];
        var day = new LocalDate(1890, 1, 1);
        var left = NodaTimeSeriesGenerator.Constant(Granularity.Day, 2).DuringLocalDay(day).WithTimeZone(zone);
        var right = left.Constant(3);
        var series = NodaTimeSeriesGenerator.Composite(left, right, (l, r) => l + r).Build();

        series.TimeZone.Should().BeSameAs(zone);
        series.CalendarVersion.Should().Be(DateTimeZoneProviders.Tzdb.VersionId);
        series.GetPoints().Should().Equal(new NodaTimeSeriesPoint<int>(
            Instant.FromUtc(1889, 12, 31, 23, 6, 32), 5));
        series.GetZonedPoints().Single().Timestamp.Offset.Should().Be(Offset.FromSeconds(3208));
    }

    [Fact]
    public void ALocalDayStartsAtTheFirstValidInstantWhenMidnightIsSkipped()
    {
        var zone = DateTimeZoneProviders.Tzdb["America/Sao_Paulo"];
        var builder = NodaTimeSeriesGenerator.Constant(Granularity.Hour, 0)
            .WithTimeZone(zone).DuringLocalDay(new LocalDate(2018, 11, 4));

        var hourly = builder.Build();
        hourly.MinDate.Should().Be(Instant.FromUtc(2018, 11, 4, 3, 0));
        hourly.Count.Should().Be(23);
        hourly.GetZonedPoints().First().Timestamp.Hour.Should().Be(1);
        builder.WithGranularity(Granularity.Day).Build().GetPoints()
            .Should().Equal(new NodaTimeSeriesPoint<int>(hourly.MinDate, 0));
    }

    [Fact]
    public void BoundedStepwiseHonorsCalendarBoundsAcrossAClockChangeAndRejectsGaps()
    {
        var first = Instant.FromUtc(2026, 3, 28, 23, 0);
        var change = Instant.FromUtc(2026, 3, 29, 22, 0);
        var last = Instant.FromUtc(2026, 3, 30, 22, 0);
        var zone = DateTimeZoneProviders.Tzdb["Europe/Berlin"];
        var builder = NodaTimeSeriesGenerator.BoundedStepwise(Granularity.Day, first, last, 0, (change, 5))
            .WithTimeZone(zone);

        var series = builder.Build();
        series.TimeZone.Should().BeSameAs(zone);
        series.MinDate.Should().Be(first);
        series.MaxDate.Should().Be(last);
        series.IsContiguous.Should().BeTrue();
        series.GetPoints().Should().Equal(new NodaTimeSeriesPoint<int>(first, 0),
            new NodaTimeSeriesPoint<int>(change, 5), new NodaTimeSeriesPoint<int>(last, 5));
        FluentActions.Invoking(() => NodaTimeSeriesGenerator.Sparse(builder)).Should().Throw<ArgumentException>();
    }
}
