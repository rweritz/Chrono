using FluentAssertions;
using System.Numerics;

namespace Aion.Test;

public sealed class TimeSeriesGeneratorTest
{
    [Fact]
    public void ConstantBuildsRequestedProfileWithConfiguredPeriodStartCountAndValue()
    {
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        var series = TimeSeriesGenerator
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
        series.GetUtcPoints().Should().Equal(
            new TimeSeriesPoint<double>(start, 12.5),
            new TimeSeriesPoint<double>(start.AddDays(1), 12.5),
            new TimeSeriesPoint<double>(start.AddDays(2), 12.5));
    }

    [Fact]
    public void RandomWalkBuildsSamePointsForSameSeed()
    {
        var start = new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero);

        var first = TimeSeriesGenerator
            .For<decimal>()
            .WithGranularity(Granularity.Hour)
            .WithStart(start)
            .WithCount(5)
            .WithSeed(42)
            .RandomWalk(100m, 2m)
            .WithProfile(TimeSeriesProfile.MemoryEfficient)
            .Build();

        var walk = TimeSeriesGenerator.RandomWalk(Granularity.Hour, 100m, 2m)
            .WithStart(start)
            .WithCount(5)
            .WithSeed(42)
            .WithProfile(TimeSeriesProfile.MemoryEfficient);

        first.Profile.Should().Be(TimeSeriesProfile.MemoryEfficient);
        first.Granularity.Should().Be(Granularity.Hour);
        first.Count.Should().Be(5);
        first.GetUtcPoints().Select(point => point.Timestamp).Should().Equal(
            start,
            start.AddHours(1),
            start.AddHours(2),
            start.AddHours(3),
            start.AddHours(4));
        first.GetUtcPoints().Should().Equal(walk.Build().GetUtcPoints());
        first.GetUtcPoints().Should().Equal(walk.Build().GetUtcPoints(), "each build restarts the seeded walk");
        first.GetValues().Select(value => decimal.Round(value, 9)).Should().Equal(
            100m, 100.672425864m, 99.236055057m, 97.738128215m, 97.829185319m);
    }

    [Fact]
    public void LinearTrendBuildsArithmeticSequence()
    {
        var start = new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero);

        var series = TimeSeriesGenerator
            .For<int>()
            .WithGranularity(Granularity.Month)
            .WithStart(start)
            .WithCount(4)
            .LinearTrend(10, 3)
            .WithProfile(TimeSeriesProfile.Balanced)
            .Build();

        series.Profile.Should().Be(TimeSeriesProfile.Balanced);
        series.GetUtcPoints().Should().Equal(
            new TimeSeriesPoint<int>(start, 10),
            new TimeSeriesPoint<int>(start.AddMonths(1), 13),
            new TimeSeriesPoint<int>(start.AddMonths(2), 16),
            new TimeSeriesPoint<int>(start.AddMonths(3), 19));
    }

    [Fact]
    public void StepFunctionBuildsConfiguredLevelsForConfiguredStepLength()
    {
        var start = new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.Zero);

        var series = TimeSeriesGenerator
            .For<int>()
            .WithGranularity(Granularity.Day)
            .WithStart(start)
            .WithCount(5)
            .StepFunction(2, 1, 5, 2)
            .WithProfile(TimeSeriesProfile.MemoryEfficient)
            .Build();

        series.GetUtcPoints().Should().Equal(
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

        var first = TimeSeriesGenerator
            .For<double>()
            .WithGranularity(Granularity.Hour)
            .WithStart(start)
            .WithCount(12)
            .WithSeed(99)
            .Constant(7.0)
            .Sparse(0.45)
            .WithProfile(TimeSeriesProfile.MemoryEfficient)
            .Build();

        var second = TimeSeriesGenerator
            .For<double>()
            .WithGranularity(Granularity.Hour)
            .WithStart(start)
            .WithCount(12)
            .WithSeed(99)
            .Constant(7.0)
            .Sparse(0.45)
            .WithProfile(TimeSeriesProfile.MemoryEfficient)
            .Build();

        var differentSeed = TimeSeriesGenerator
            .For<double>()
            .WithGranularity(Granularity.Hour)
            .WithStart(start)
            .WithCount(12)
            .WithSeed(100)
            .Constant(7.0)
            .Sparse(0.45)
            .WithProfile(TimeSeriesProfile.MemoryEfficient)
            .Build();

        first.GetUtcPoints().Should().Equal(second.GetUtcPoints());
        first.GetUtcPoints().Should().NotEqual(differentSeed.GetUtcPoints());
        first.GetUtcPoints().Select(point => point.Timestamp).Should().Equal(
            start.AddHours(1), start.AddHours(2), start.AddHours(3), start.AddHours(4), start.AddHours(9), start.AddHours(11));

        var explicitTimestamps = first.GetUtcPoints().Select(point => point.Timestamp).ToHashSet();
        var missingTimestamp = Enumerable.Range(0, 12)
            .Select(offset => start.AddHours(offset))
            .First(timestamp => !explicitTimestamps.Contains(timestamp));

        first.TryGetValue(missingTimestamp, out _).Should().BeFalse();
    }

    [Fact]
    public void SeasonalBuildsPeriodAlignedDeterministicCycle()
    {
        var start = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);

        var first = TimeSeriesGenerator
            .For<double>()
            .WithGranularity(Granularity.Hour)
            .WithStart(start)
            .WithCount(5)
            .WithSeed(17)
            .Seasonal(amplitude: 10.0, cycleLength: 4, baseline: 50.0)
            .Build();

        var second = TimeSeriesGenerator
            .For<double>()
            .WithGranularity(Granularity.Hour)
            .WithStart(start)
            .WithCount(5)
            .WithSeed(17)
            .Seasonal(amplitude: 10.0, cycleLength: 4, baseline: 50.0)
            .Build();

        first.GetUtcPoints().Should().Equal(second.GetUtcPoints());
        first.GetUtcPoints().Select(point => point.Timestamp).Should().Equal(
            start,
            start.AddHours(1),
            start.AddHours(2),
            start.AddHours(3),
            start.AddHours(4));
        var values = first.GetUtcPoints().Select(point => point.Value).ToArray();
        values[0].Should().BeApproximately(50.0, 0.000001);
        values[1].Should().BeApproximately(60.0, 0.000001);
        values[2].Should().BeApproximately(50.0, 0.000001);
        values[3].Should().BeApproximately(40.0, 0.000001);
        values[4].Should().BeApproximately(50.0, 0.000001);
    }

    [Fact]
    public void SawtoothBuildsRepeatingRamp()
    {
        var start = new DateTimeOffset(2026, 7, 1, 0, 0, 0, TimeSpan.Zero);

        var series = TimeSeriesGenerator
            .Sawtooth(Granularity.Day, amplitude: 6, cycleLength: 3)
            .WithStart(start)
            .WithCount(5)
            .Build();

        series.Granularity.Should().Be(Granularity.Day);
        series.GetUtcPoints().Should().Equal(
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

        var series = TimeSeriesGenerator
            .For<double>()
            .WithGranularity(Granularity.HalfHour)
            .WithStart(start)
            .WithCount(5)
            .Impulse(baseline: 1.5, (2, 9.0), (4, -2.0))
            .Build();

        series.GetUtcPoints().Should().Equal(
            new TimeSeriesPoint<double>(start, 1.5),
            new TimeSeriesPoint<double>(start.AddMinutes(30), 1.5),
            new TimeSeriesPoint<double>(start.AddMinutes(60), 9.0),
            new TimeSeriesPoint<double>(start.AddMinutes(90), 1.5),
            new TimeSeriesPoint<double>(start.AddMinutes(120), -2.0));
    }

    [Fact]
    public void CompositeCombinesAlignedGeneratorOutputs()
    {
        var start = new DateTimeOffset(2026, 9, 1, 0, 0, 0, TimeSpan.Zero);
        var baseline = TimeSeriesGenerator
            .For<double>()
            .WithGranularity(Granularity.Hour)
            .WithProfile(TimeSeriesProfile.Balanced)
            .WithStart(start)
            .WithCount(4)
            .Constant(10.0);
        var spikes = TimeSeriesGenerator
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
        series.GetUtcPoints().Should().Equal(
            new TimeSeriesPoint<double>(start, 10.0),
            new TimeSeriesPoint<double>(start.AddHours(1), 15.0),
            new TimeSeriesPoint<double>(start.AddHours(2), 10.0),
            new TimeSeriesPoint<double>(start.AddHours(3), 8.0));
    }

    [Fact]
    public void NamedFactoriesSelectTheSamePatternAsTheGeneralBuilder()
    {
        var general = TimeSeriesGenerator.For<decimal>(Granularity.Day);

        AssertSame(TimeSeriesGenerator.SeededRandom<decimal>(Granularity.Day), general);
        AssertSame(TimeSeriesGenerator.Constant(Granularity.Day, 3m), general.Constant(3m));
        AssertSame(TimeSeriesGenerator.RandomWalk(Granularity.Day, 100m, 2m), general.RandomWalk(100m, 2m));
        AssertSame(TimeSeriesGenerator.LinearTrend(Granularity.Day, 10m, 3m), general.LinearTrend(10m, 3m));
        AssertSame(TimeSeriesGenerator.StepFunction(Granularity.Day, 2, 1m, 5m), general.StepFunction(2, 1m, 5m));
        AssertSame(TimeSeriesGenerator.Seasonal(Granularity.Day, 10m, 4, 50m, 1m), general.Seasonal(10m, 4, 50m, 1m));
        AssertSame(TimeSeriesGenerator.Sawtooth(Granularity.Day, 6m, 3, 50m), general.Sawtooth(6m, 3, 50m));
        AssertSame(TimeSeriesGenerator.Impulse(Granularity.Day, 1m, (2, 9m)), general.Impulse(1m, (2, 9m)));

        static void AssertSame(TimeSeriesGeneratorBuilder<decimal> named, TimeSeriesGeneratorBuilder<decimal> selected)
        {
            var expected = selected.WithCount(8).WithSeed(17).Build();
            var actual = named.WithCount(8).WithSeed(17).Build();
            actual.Granularity.Should().Be(Granularity.Day);
            actual.GetUtcPoints().Should().Equal(expected.GetUtcPoints());
        }
    }

    [Fact]
    public void BuildMaterializesDeterministicSeries()
    {
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        var first = TimeSeriesGenerator
            .For<double>()
            .WithGranularity(Granularity.Hour)
            .WithCount(4)
            .WithStart(start)
            .WithSeed(1234)
            .WithProfile(TimeSeriesProfile.MemoryEfficient)
            .Build();

        var second = TimeSeriesGenerator
            .For<double>()
            .WithGranularity(Granularity.Hour)
            .WithCount(4)
            .WithStart(start)
            .WithSeed(1234)
            .WithProfile(TimeSeriesProfile.MemoryEfficient)
            .Build();

        first.Profile.Should().Be(TimeSeriesProfile.MemoryEfficient);
        first.Granularity.Should().Be(Granularity.Hour);
        first.Count.Should().Be(4);
        first.MinDate.Should().Be(start);
        first.MaxDate.Should().Be(start.AddHours(3));
        first.GetValues().Should().Equal(4.0, 9.0, 3.0, 9.0);
        first.GetUtcPoints().Should().Equal(second.GetUtcPoints());
    }

    [Fact]
    public void BranchingASeededBuilderDoesNotChangeItsOriginalConfigurationOrShareItsResults()
    {
        var start = DateTimeOffset.UnixEpoch;
        var builder = TimeSeriesGenerator.For<int>().WithStart(start).WithCount(4).WithSeed(1234);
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
        var steps = TimeSeriesGenerator.StepFunction(Granularity.Hour, 1, levels)
            .WithStart(DateTimeOffset.UnixEpoch).WithCount(3);
        var impulses = TimeSeriesGenerator.Impulse(Granularity.Hour, 0, spikes)
            .WithStart(DateTimeOffset.UnixEpoch).WithCount(3);
        var composite = TimeSeriesGenerator.Composite(steps, impulses, static (left, right) => left + right);

        levels[0] = 100;
        spikes[0] = (0, 100);
        var branch = steps.StepFunction(1, 7);
        var sparse = TimeSeriesGenerator.Sparse(composite);
        var allMissing = sparse.WithGapProbability(1);

        branch.Build().GetValues().Should().Equal(7, 7, 7);
        allMissing.Build().GetUtcPoints().Should().BeEmpty();
        sparse.Build().GetValues().Should().Equal(0, 12, 2);
        composite.Build().GetValues().Should().Equal(0, 12, 2);
    }

    [Fact]
    public void EmptyAndInvalidConfigurationsKeepTheirPublicBehavior()
    {
        TimeSeriesGenerator.For<int>().Build().GetUtcPoints().Should().BeEmpty();
        TimeSeriesGenerator.Constant(Granularity.Hour, 0).Build().GetUtcPoints().Should().BeEmpty();

        var step = TimeSeriesGenerator.StepFunction(Granularity.Hour, 1, 0);
        FluentActions.Invoking(() => step.WithCount(-1)).Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => step.StepFunction(0, 1)).Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => step.StepFunction(1)).Should().Throw<ArgumentException>();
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
        var series = TimeSeriesGenerator.Constant(Granularity.NonStandard, 42)
            .WithStart(start)
            .WithCount(2)
            .Build();

        series.Granularity.Should().Be(Granularity.NonStandard);
        series.GetUtcPoints().Should().Equal(
            new TimeSeriesPoint<int>(start, 42),
            new TimeSeriesPoint<int>(start.AddDays(1), 42));
    }

    private static void BuildAndAssert<T>(TimeSeriesProfile profile)
        where T : struct, INumber<T>
    {
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        var series = TimeSeriesGenerator
            .For<T>()
            .WithGranularity(Granularity.Hour)
            .WithCount(3)
            .WithStart(start)
            .WithSeed(5678)
            .WithProfile(profile)
            .Build();

        series.GetUtcPoints().Should().HaveCount(3);
        series.GetUtcPoints().Select(point => point.Timestamp).Should().Equal(
            start,
            start.AddHours(1),
            start.AddHours(2));

        var repeated = TimeSeriesGenerator
            .For<T>()
            .WithGranularity(Granularity.Hour)
            .WithCount(3)
            .WithStart(start)
            .WithSeed(5678)
            .WithProfile(profile)
            .Build();

        series.GetUtcPoints().Should().Equal(repeated.GetUtcPoints());
        series.Profile.Should().Be(profile);
    }
}
