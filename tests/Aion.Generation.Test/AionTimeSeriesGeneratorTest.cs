using FluentAssertions;
using System.Numerics;

namespace Aion.Generation.Test;

public sealed class AionTimeSeriesGeneratorTest
{
    [Fact]
    public void ConstantBuildsRequestedProfileWithConfiguredPeriodStartCountAndValue()
    {
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        var series = AionTimeSeriesGenerator
            .For<double>()
            .WithGranularity(Granularity.Day)
            .WithStart(start)
            .WithCount(3)
            .Constant(12.5)
            .WithProfile(TimeSeriesProfile.Balanced)
            .Build();

        series.Profile.Should().Be(TimeSeriesProfile.Balanced);
        series.Granularity.Should().Be(Granularity.Day);
        series.Count.Should().Be(3);
        series.GetPoints().Should().Equal(
            new TimeSeriesPoint<double>(start, 12.5),
            new TimeSeriesPoint<double>(start.AddDays(1), 12.5),
            new TimeSeriesPoint<double>(start.AddDays(2), 12.5));
    }

    [Fact]
    public void RandomWalkBuildsSamePointsForSameSeed()
    {
        var start = new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero);

        var first = AionTimeSeriesGenerator
            .For<decimal>()
            .WithGranularity(Granularity.Hour)
            .WithStart(start)
            .WithCount(5)
            .WithSeed(42)
            .RandomWalk(100m, 2m)
            .WithProfile(TimeSeriesProfile.MemoryEfficient)
            .Build();

        var walk = TimeSeriesGenerator.RandomWalk<decimal>(Granularity.Hour)
            .WithStart(start)
            .WithCount(5)
            .WithSeed(42)
            .WithInitialValue(100m)
            .WithVolatility(2m)
            .WithProfile(TimeSeriesProfile.MemoryEfficient);

        first.Profile.Should().Be(TimeSeriesProfile.MemoryEfficient);
        first.Granularity.Should().Be(Granularity.Hour);
        first.Count.Should().Be(5);
        first.GetPoints().Select(point => point.Timestamp).Should().Equal(
            start,
            start.AddHours(1),
            start.AddHours(2),
            start.AddHours(3),
            start.AddHours(4));
        first.GetPoints().Should().Equal(walk.Build().GetPoints());
        first.GetPoints().Should().Equal(walk.Build().GetPoints(), "each build restarts the seeded walk");
        first.GetValues().Select(value => decimal.Round(value, 9)).Should().Equal(
            100m, 100.672425864m, 99.236055057m, 97.738128215m, 97.829185319m);
    }

    [Fact]
    public void LinearTrendBuildsArithmeticSequence()
    {
        var start = new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero);

        var series = AionTimeSeriesGenerator
            .For<int>()
            .WithGranularity(Granularity.Month)
            .WithStart(start)
            .WithCount(4)
            .LinearTrend(10, 3)
            .WithProfile(TimeSeriesProfile.Balanced)
            .Build();

        series.Profile.Should().Be(TimeSeriesProfile.Balanced);
        series.GetPoints().Should().Equal(
            new TimeSeriesPoint<int>(start, 10),
            new TimeSeriesPoint<int>(start.AddMonths(1), 13),
            new TimeSeriesPoint<int>(start.AddMonths(2), 16),
            new TimeSeriesPoint<int>(start.AddMonths(3), 19));
    }

    [Fact]
    public void StepFunctionBuildsConfiguredLevelsForConfiguredStepLength()
    {
        var start = new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.Zero);

        var series = AionTimeSeriesGenerator
            .For<int>()
            .WithGranularity(Granularity.Day)
            .WithStart(start)
            .WithCount(5)
            .StepFunction(2, 1, 5, 2)
            .WithProfile(TimeSeriesProfile.MemoryEfficient)
            .Build();

        series.GetPoints().Should().Equal(
            new TimeSeriesPoint<int>(start, 1),
            new TimeSeriesPoint<int>(start.AddDays(1), 1),
            new TimeSeriesPoint<int>(start.AddDays(2), 5),
            new TimeSeriesPoint<int>(start.AddDays(3), 5),
            new TimeSeriesPoint<int>(start.AddDays(4), 2));
    }

    [Fact]
    public void SparseGeneratorBuildsSameGapsForSameSeedAndLeavesActualMissingPoints()
    {
        var start = new DateTimeOffset(2026, 5, 1, 0, 0, 0, TimeSpan.Zero);

        var first = AionTimeSeriesGenerator
            .For<double>()
            .WithGranularity(Granularity.Hour)
            .WithStart(start)
            .WithCount(12)
            .WithSeed(99)
            .Constant(7.0)
            .Sparse(0.45)
            .WithProfile(TimeSeriesProfile.MemoryEfficient)
            .Build();

        var second = AionTimeSeriesGenerator
            .For<double>()
            .WithGranularity(Granularity.Hour)
            .WithStart(start)
            .WithCount(12)
            .WithSeed(99)
            .Constant(7.0)
            .Sparse(0.45)
            .WithProfile(TimeSeriesProfile.MemoryEfficient)
            .Build();

        var differentSeed = AionTimeSeriesGenerator
            .For<double>()
            .WithGranularity(Granularity.Hour)
            .WithStart(start)
            .WithCount(12)
            .WithSeed(100)
            .Constant(7.0)
            .Sparse(0.45)
            .WithProfile(TimeSeriesProfile.MemoryEfficient)
            .Build();

        first.GetPoints().Should().Equal(second.GetPoints());
        first.GetPoints().Should().NotEqual(differentSeed.GetPoints());
        first.GetPoints().Select(point => point.Timestamp).Should().Equal(
            start.AddHours(1), start.AddHours(2), start.AddHours(3), start.AddHours(4), start.AddHours(9), start.AddHours(11));

        var explicitTimestamps = first.GetPoints().Select(point => point.Timestamp).ToHashSet();
        var missingTimestamp = Enumerable.Range(0, 12)
            .Select(offset => start.AddHours(offset))
            .First(timestamp => !explicitTimestamps.Contains(timestamp));

        first.TryGetValue(missingTimestamp, out _).Should().BeFalse();
    }

    [Fact]
    public void SeasonalBuildsPeriodAlignedDeterministicCycle()
    {
        var start = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);

        var first = AionTimeSeriesGenerator
            .For<double>()
            .WithGranularity(Granularity.Hour)
            .WithStart(start)
            .WithCount(5)
            .WithSeed(17)
            .Seasonal(amplitude: 10.0, cycleLength: 4, baseline: 50.0)
            .Build();

        var second = AionTimeSeriesGenerator
            .For<double>()
            .WithGranularity(Granularity.Hour)
            .WithStart(start)
            .WithCount(5)
            .WithSeed(17)
            .Seasonal(amplitude: 10.0, cycleLength: 4, baseline: 50.0)
            .Build();

        first.GetPoints().Should().Equal(second.GetPoints());
        first.GetPoints().Select(point => point.Timestamp).Should().Equal(
            start,
            start.AddHours(1),
            start.AddHours(2),
            start.AddHours(3),
            start.AddHours(4));
        var values = first.GetPoints().Select(point => point.Value).ToArray();
        values[0].Should().BeApproximately(50.0, 0.000001);
        values[1].Should().BeApproximately(60.0, 0.000001);
        values[2].Should().BeApproximately(50.0, 0.000001);
        values[3].Should().BeApproximately(40.0, 0.000001);
        values[4].Should().BeApproximately(50.0, 0.000001);
    }

    [Fact]
    public void SeasonalFacadeBuildsDeterministicConfigurableCycle()
    {
        var start = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);

        var first = TimeSeriesGenerator
            .Seasonal<double>(Granularity.Hour)
            .WithStart(start)
            .WithCount(5)
            .WithSeed(17)
            .WithAmplitude(10.0)
            .WithCycleLength(4)
            .WithBaseline(50.0)
            .WithProfile(TimeSeriesProfile.Balanced)
            .Build();

        var second = TimeSeriesGenerator
            .Seasonal<double>(Granularity.Hour)
            .WithStart(start)
            .WithCount(5)
            .WithSeed(17)
            .WithAmplitude(10.0)
            .WithCycleLength(4)
            .WithBaseline(50.0)
            .WithProfile(TimeSeriesProfile.Balanced)
            .Build();

        first.Profile.Should().Be(TimeSeriesProfile.Balanced);
        first.GetPoints().Should().Equal(second.GetPoints());
        var values = first.GetPoints().Select(point => point.Value).ToArray();
        values[0].Should().BeApproximately(50.0, 0.000001);
        values[1].Should().BeApproximately(60.0, 0.000001);
        values[2].Should().BeApproximately(50.0, 0.000001);
        values[3].Should().BeApproximately(40.0, 0.000001);
        values[4].Should().BeApproximately(50.0, 0.000001);
    }

    [Fact]
    public void SawtoothFacadeBuildsRepeatingRamp()
    {
        var start = new DateTimeOffset(2026, 7, 1, 0, 0, 0, TimeSpan.Zero);

        var series = TimeSeriesGenerator
            .Sawtooth<int>(Granularity.Day)
            .WithStart(start)
            .WithCount(5)
            .WithAmplitude(6)
            .WithCycleLength(3)
            .Build();

        series.Granularity.Should().Be(Granularity.Day);
        series.GetPoints().Should().Equal(
            new TimeSeriesPoint<int>(start, 0),
            new TimeSeriesPoint<int>(start.AddDays(1), 2),
            new TimeSeriesPoint<int>(start.AddDays(2), 4),
            new TimeSeriesPoint<int>(start.AddDays(3), 0),
            new TimeSeriesPoint<int>(start.AddDays(4), 2));
    }

    [Fact]
    public void ImpulseBuildsBaselineWithConfiguredSpikes()
    {
        var start = new DateTimeOffset(2026, 8, 1, 0, 0, 0, TimeSpan.Zero);

        var series = AionTimeSeriesGenerator
            .For<double>()
            .WithGranularity(Granularity.HalfHour)
            .WithStart(start)
            .WithCount(5)
            .Impulse(baseline: 1.5, (2, 9.0), (4, -2.0))
            .Build();

        series.GetPoints().Should().Equal(
            new TimeSeriesPoint<double>(start, 1.5),
            new TimeSeriesPoint<double>(start.AddMinutes(30), 1.5),
            new TimeSeriesPoint<double>(start.AddMinutes(60), 9.0),
            new TimeSeriesPoint<double>(start.AddMinutes(90), 1.5),
            new TimeSeriesPoint<double>(start.AddMinutes(120), -2.0));
    }

    [Fact]
    public void ImpulseFacadeBuildsRequestedProfileWithConfiguredSpikes()
    {
        var start = new DateTimeOffset(2026, 8, 1, 0, 0, 0, TimeSpan.Zero);

        var series = TimeSeriesGenerator
            .Impulse<double>(Granularity.HalfHour)
            .WithStart(start)
            .WithCount(5)
            .WithBaseline(1.5)
            .WithSpikes((2, 9.0), (4, -2.0))
            .WithProfile(TimeSeriesProfile.Balanced)
            .Build();

        series.Profile.Should().Be(TimeSeriesProfile.Balanced);
        series.Granularity.Should().Be(Granularity.HalfHour);
        series.GetPoints().Should().Equal(
            new TimeSeriesPoint<double>(start, 1.5),
            new TimeSeriesPoint<double>(start.AddMinutes(30), 1.5),
            new TimeSeriesPoint<double>(start.AddMinutes(60), 9.0),
            new TimeSeriesPoint<double>(start.AddMinutes(90), 1.5),
            new TimeSeriesPoint<double>(start.AddMinutes(120), -2.0));
    }

    [Fact]
    public void CompositeFacadeCombinesAlignedGeneratorOutputs()
    {
        var start = new DateTimeOffset(2026, 9, 1, 0, 0, 0, TimeSpan.Zero);
        var baseline = AionTimeSeriesGenerator
            .For<double>()
            .WithGranularity(Granularity.Hour)
            .WithProfile(TimeSeriesProfile.Balanced)
            .WithStart(start)
            .WithCount(4)
            .Constant(10.0);
        var spikes = AionTimeSeriesGenerator
            .For<double>()
            .WithGranularity(Granularity.Hour)
            .WithStart(start)
            .WithCount(4)
            .Impulse(0.0, (1, 5.0), (3, -2.0));

        var series = TimeSeriesGenerator
            .Composite(baseline, spikes, static (left, right) => left + right)
            .Build();

        series.Profile.Should().Be(TimeSeriesProfile.Balanced);
        series.Granularity.Should().Be(Granularity.Hour);
        series.GetPoints().Should().Equal(
            new TimeSeriesPoint<double>(start, 10.0),
            new TimeSeriesPoint<double>(start.AddHours(1), 15.0),
            new TimeSeriesPoint<double>(start.AddHours(2), 10.0),
            new TimeSeriesPoint<double>(start.AddHours(3), 8.0));
    }

    [Fact]
    public void BuildMaterializesDeterministicSeries()
    {
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        var first = AionTimeSeriesGenerator
            .For<double>()
            .WithGranularity(Granularity.Hour)
            .WithCount(4)
            .StartingAt(start)
            .WithSeed(1234)
            .WithProfile(TimeSeriesProfile.MemoryEfficient)
            .Build();

        var second = AionTimeSeriesGenerator
            .For<double>()
            .WithGranularity(Granularity.Hour)
            .WithCount(4)
            .StartingAt(start)
            .WithSeed(1234)
            .WithProfile(TimeSeriesProfile.MemoryEfficient)
            .Build();

        first.Profile.Should().Be(TimeSeriesProfile.MemoryEfficient);
        first.Granularity.Should().Be(Granularity.Hour);
        first.Count.Should().Be(4);
        first.MinDate.Should().Be(start);
        first.MaxDate.Should().Be(start.AddHours(3));
        first.GetValues().Should().Equal(4.0, 9.0, 3.0, 9.0);
        first.GetPoints().Should().Equal(second.GetPoints());
    }

    [Fact]
    public void BranchingASeededBuilderDoesNotChangeItsOriginalConfigurationOrShareItsResults()
    {
        var start = DateTimeOffset.UnixEpoch;
        var builder = AionTimeSeriesGenerator.For<int>().WithStart(start).WithCount(4).WithSeed(1234);
        var branch = builder.WithSeed(42);

        builder.Build()[start] = -1;

        builder.Build().GetValues().Should().Equal(4, 9, 3, 9);
        branch.Build().GetValues().Should().Equal(7, 2, 2, 5);
    }

    [Fact]
    public void CompositionKeepsItsOriginalBuildersAndSnapshotsStepLevelsAndSpikes()
    {
        var levels = new[] { 0, 2 };
        var spikes = new[] { (Index: 1, Value: 10) };
        var steps = TimeSeriesGenerator.StepFunction<int>(Granularity.Hour)
            .WithStart(DateTimeOffset.UnixEpoch).WithCount(3).WithValues(levels);
        var impulses = TimeSeriesGenerator.Impulse<int>(Granularity.Hour)
            .WithStart(DateTimeOffset.UnixEpoch).WithCount(3).WithSpikes(spikes);
        var composite = TimeSeriesGenerator.Composite(steps, impulses, static (left, right) => left + right);

        levels[0] = 100;
        spikes[0] = (0, 100);
        var branch = steps.WithValues(7);
        var sparse = TimeSeriesGenerator.Sparse(composite);
        var allMissing = sparse.WithGapProbability(1);

        branch.Build().GetValues().Should().Equal(7, 7, 7);
        allMissing.Build().Should().BeEmpty();
        sparse.Build().GetValues().Should().Equal(0, 12, 2);
        composite.Build().GetValues().Should().Equal(0, 12, 2);
    }

    [Fact]
    public void EmptyAndInvalidConfigurationsKeepTheirPublicBehavior()
    {
        AionTimeSeriesGenerator.For<int>().Build().Should().BeEmpty();
        TimeSeriesGenerator.Constant<int>(Granularity.Hour).Build().Should().BeEmpty();

        var step = TimeSeriesGenerator.StepFunction<int>(Granularity.Hour);
        FluentActions.Invoking(() => step.WithCount(-1)).Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => step.WithStepLength(0)).Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => step.WithValues()).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => step.WithStart(DateTimeOffset.UnixEpoch.AddTicks(1)).WithCount(1).Build())
            .Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData(TimeSeriesProfile.Performance)]
    [InlineData(TimeSeriesProfile.Balanced)]
    [InlineData(TimeSeriesProfile.MemoryEfficient)]
    public void BuildMaterializesSupportedProfilesAcrossNumericTypes(TimeSeriesProfile profile)
    {
        BuildAndAssert<int>(profile);
        BuildAndAssert<long>(profile);
        BuildAndAssert<float>(profile);
        BuildAndAssert<decimal>(profile);
        BuildAndAssert<byte>(profile);
        BuildAndAssert<sbyte>(profile);
    }

    [Fact]
    public void NonStandardGeneratorsPreserveArbitraryTimestamps()
    {
        var start = DateTimeOffset.UnixEpoch.AddTicks(3);
        var series = TimeSeriesGenerator.Constant<int>(Granularity.NonStandard)
            .WithStart(start)
            .WithCount(2)
            .WithValue(42)
            .Build();

        series.Granularity.Should().Be(Granularity.NonStandard);
        series.GetPoints().Should().Equal(
            new TimeSeriesPoint<int>(start, 42),
            new TimeSeriesPoint<int>(start.AddDays(1), 42));
    }

    private static void BuildAndAssert<T>(TimeSeriesProfile profile)
        where T : struct, INumber<T>
    {
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        var series = AionTimeSeriesGenerator
            .For<T>()
            .WithGranularity(Granularity.Hour)
            .WithCount(3)
            .StartingAt(start)
            .WithSeed(5678)
            .WithProfile(profile)
            .Build();

        series.GetPoints().Should().HaveCount(3);
        series.GetPoints().Select(point => point.Timestamp).Should().Equal(
            start,
            start.AddHours(1),
            start.AddHours(2));

        var repeated = AionTimeSeriesGenerator
            .For<T>()
            .WithGranularity(Granularity.Hour)
            .WithCount(3)
            .StartingAt(start)
            .WithSeed(5678)
            .WithProfile(profile)
            .Build();

        series.GetPoints().Should().Equal(repeated.GetPoints());
        series.Profile.Should().Be(profile);
    }
}
