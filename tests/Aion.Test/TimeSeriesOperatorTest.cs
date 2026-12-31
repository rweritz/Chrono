using FluentAssertions;

namespace Aion.Test;

public class TimeSeriesOperatorTest
{
    private static DateTimeOffset Hour(int index) => DateTimeOffset.UnixEpoch.AddHours(index);

    [Theory]
    [InlineData(TimeSeriesProfile.Performance)]
    [InlineData(TimeSeriesProfile.Balanced)]
    [InlineData(TimeSeriesProfile.MemoryEfficient)]
    public void Operators_ShouldChainOverTheIntersectionWithoutChangingInputs(TimeSeriesProfile profile)
    {
        var load = TimeSeries<double>.Create(Granularity.Hour, profile);
        var solar = TimeSeries<double>.Create(Granularity.Hour, profile);
        load[Hour(0)] = 12;
        load[Hour(1)] = 5;
        load[Hour(3)] = 8;
        solar[Hour(0)] = 3;
        solar[Hour(2)] = 6;
        solar[Hour(3)] = 2;
        var originalLoad = load.GetUtcPoints().ToArray();
        var originalSolar = solar.GetUtcPoints().ToArray();

        var result = (load - solar) * 2d;
        AssertSame(result, TimeSeriesMath.Multiply(TimeSeriesMath.Subtract(load, solar), 2d));
        result.GetUtcPoints().Should().Equal(new TimeSeriesPoint<double>(Hour(0), 18), new TimeSeriesPoint<double>(Hour(3), 12));
        result[Hour(0)] = -1;

        CheckOperators(load, solar);
        (load - 2d)[Hour(1)].Should().Be(3);
        load.GetUtcPoints().Should().Equal(originalLoad);
        solar.GetUtcPoints().Should().Equal(originalSolar);
    }

    [Fact]
    public void IrregularOperators_ShouldPreserveExplicitPoints()
    {
        var left = TimeSeries<double>.CreateIrregular();
        var right = TimeSeries<double>.CreateIrregular();
        left[Hour(0)] = 12;
        left[Hour(3)] = 9;
        right[Hour(0)] = 4;
        right[Hour(2)] = 7;

        CheckOperators(left, right);
        var result = (left / right) - 2d;
        result.GetUtcPoints().Should().Equal(new TimeSeriesPoint<double>(Hour(0), 1));
    }

    [Fact]
    public void MixedProfiles_ShouldRespectOperandOrderAndCompressTheIntersectionIntoRuns()
    {
        var left = TimeSeries<double>.Create(Granularity.Hour, TimeSeriesProfile.Balanced);
        var right = TimeSeries<double>.Create(Granularity.Hour, TimeSeriesProfile.MemoryEfficient);
        left.SetSegment(Hour(0), Hour(7), 12);
        right.SetSegment(Hour(1), Hour(6), 4);
        left.SetSegment(Hour(2), Hour(4), 9);

        CheckOperators(left, right);
        CheckOperators(right, left);
        var result = (left - right) - 2d;
        result.GetRuns().Should().Equal(
            new TimeSeriesRun<double>(Hour(1), Hour(2), 6),
            new TimeSeriesRun<double>(Hour(2), Hour(4), 3),
            new TimeSeriesRun<double>(Hour(4), Hour(6), 6));
    }

    [Fact]
    public void ScalarSubtraction_ShouldSkipGaps()
    {
        var series = TimeSeries<int>.Create(Granularity.Hour);
        series[Hour(0)] = 1;
        series[Hour(2)] = 7;
        var result = TimeSeriesMath.Subtract(series, 3);

        result.GetUtcPoints().Should().Equal(new TimeSeriesPoint<int>(Hour(0), -2), new TimeSeriesPoint<int>(Hour(2), 4));
    }

    [Fact]
    public void IntegerDivisionByZero_ShouldThrowForSeriesAndScalar()
    {
        var numerator = TimeSeries<int>.Create(Granularity.Hour);
        var zero = TimeSeries<int>.Create(Granularity.Hour, TimeSeriesProfile.Balanced);
        numerator[Hour(0)] = 3;
        zero[Hour(0)] = 0;

        Assert.Throws<DivideByZeroException>(() => TimeSeriesMath.Divide(numerator, zero));
        Assert.Throws<DivideByZeroException>(() => numerator / zero);
        Assert.Throws<DivideByZeroException>(() => TimeSeriesMath.Divide(numerator, 0));
        Assert.Throws<DivideByZeroException>(() => numerator / 0);
    }

    [Fact]
    public void FloatingPointDivisionByZero_ShouldPreserveInfinityAndNaN()
    {
        var numerator = TimeSeries<double>.Create(Granularity.Hour);
        var zero = TimeSeries<double>.Create(Granularity.Hour, TimeSeriesProfile.MemoryEfficient);
        numerator[Hour(0)] = 3;
        numerator[Hour(1)] = 0;
        zero.SetSegment(Hour(0), Hour(2), 0);

        var quotient = numerator / zero;
        AssertSame(quotient, TimeSeriesMath.Divide(numerator, zero));
        AssertSame(numerator / 0d, TimeSeriesMath.Divide(numerator, 0d));
        quotient[Hour(0)].Should().Be(double.PositiveInfinity);
        double.IsNaN(quotient[Hour(1)]).Should().BeTrue();
    }

    [Fact]
    public void Operators_ShouldEvaluateOnlyCommonTimestampsAndPreserveBothOperands()
    {
        var start = DateTimeOffset.UnixEpoch;
        var middle = start.AddMinutes(5);
        var left = TimeSeries<double>.Create(Granularity.FiveMinutes);
        var right = TimeSeries<double>.Create(Granularity.FiveMinutes);
        left[start] = 1;
        left[middle] = 12;
        right[middle] = 3;
        right[start.AddMinutes(10)] = 20;

        (left + right).GetUtcPoints().Should().Equal(new TimeSeriesPoint<double>(middle, 15));
        (left - right).GetUtcPoints().Should().Equal(new TimeSeriesPoint<double>(middle, 9));
        (left * right).GetUtcPoints().Should().Equal(new TimeSeriesPoint<double>(middle, 36));
        (left / right).GetUtcPoints().Should().Equal(new TimeSeriesPoint<double>(middle, 4));
        left[middle].Should().Be(12);
        right[middle].Should().Be(3);
    }

    [Fact]
    public void DifferentPeriods_ShouldRequireAnExplicitConversion()
    {
        var hours = TimeSeries<int>.Create(Granularity.Hour);
        var days = TimeSeries<int>.Create(Granularity.Day);
        var start = DateTimeOffset.UnixEpoch;
        hours[start] = 12;
        days[start] = 7;

        Assert.Throws<InvalidOperationException>(() => TimeSeriesMath.Multiply(hours, days));
        Assert.Throws<InvalidOperationException>(() => hours + days);
        (hours.Sum(Granularity.Day) + days)[start].Should().Be(19);
    }

    [Fact]
    public void CalendarAddition_WithUnionWithZero_ShouldIncludeAllMonths()
    {
        var jan = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var feb = jan.AddMonths(1);
        var mar = jan.AddMonths(2);
        var a = TimeSeries<int>.Create(Granularity.Month);
        var b = TimeSeries<int>.Create(Granularity.Month);
        a[jan] = 2;
        a[feb] = 4;
        b[feb] = 10;
        b[mar] = 20;

        var sum = TimeSeriesMath.Add(a, b, MissingValuePolicy.UnionWithZero);

        sum.Count.Should().Be(3);
        sum[jan].Should().Be(2);
        sum[feb].Should().Be(14);
        sum[mar].Should().Be(20);
    }

    private static void CheckOperators(TimeSeries<double> left, TimeSeries<double> right)
    {
        AssertSame(left + right, TimeSeriesMath.Add(left, right));
        AssertSame(left - right, TimeSeriesMath.Subtract(left, right));
        AssertSame(left * right, TimeSeriesMath.Multiply(left, right));
        AssertSame(left / right, TimeSeriesMath.Divide(left, right));
        AssertSame(left + 2d, TimeSeriesMath.Add(left, 2d));
        AssertSame(left - 2d, TimeSeriesMath.Subtract(left, 2d));
        AssertSame(left * 2d, TimeSeriesMath.Multiply(left, 2d));
        AssertSame(left / 2d, TimeSeriesMath.Divide(left, 2d));
    }

    private static void AssertSame(TimeSeries<double> actual, TimeSeries<double> expected)
    {
        actual.Profile.Should().Be(expected.Profile);
        actual.Granularity.Should().Be(expected.Granularity);
        actual.GetUtcPoints().Should().Equal(expected.GetUtcPoints());
    }
}
