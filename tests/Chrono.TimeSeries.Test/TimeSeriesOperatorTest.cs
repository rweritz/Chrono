using FluentAssertions;

namespace Chrono.TimeSeries.Test;

public class TimeSeriesOperatorTest
{
    private static DateTimeOffset Hour(int index) => DateTimeOffset.UnixEpoch.AddHours(index);

    [Fact]
    public void SlotOperators_ShouldChainOverTheIntersectionWithoutChangingInputs()
    {
        var load = new SlotTimeSeries<double>(Period.Hour) { [Hour(0)] = 12, [Hour(1)] = 5, [Hour(3)] = 8 };
        var solar = new SlotTimeSeries<double>(Period.Hour) { [Hour(0)] = 3, [Hour(2)] = 6, [Hour(3)] = 2 };
        var originalLoad = load.GetPoints().ToArray();
        var originalSolar = solar.GetPoints().ToArray();

        SlotTimeSeries<double> result = (load - solar) * 2d;
        AssertSparse(result, TimeSeriesMath.Multiply(TimeSeriesMath.Subtract(load, solar), 2d));
        result.GetPoints().Should().Equal(new TimeSeriesPoint<double>(Hour(0), 18), new TimeSeriesPoint<double>(Hour(3), 12));
        result[Hour(0)] = -1;

        AssertSparse(load + solar, TimeSeriesMath.Add(load, solar));
        AssertSparse(load - solar, TimeSeriesMath.Subtract(load, solar));
        AssertSparse(load * solar, TimeSeriesMath.Multiply(load, solar));
        AssertSparse(load / solar, TimeSeriesMath.Divide(load, solar));
        AssertSparse(load + 2d, TimeSeriesMath.Add(load, 2d));
        AssertSparse(load - 2d, TimeSeriesMath.Subtract(load, 2d));
        AssertSparse(load * 2d, TimeSeriesMath.Multiply(load, 2d));
        AssertSparse(load / 2d, TimeSeriesMath.Divide(load, 2d));
        (load - 2d)[Hour(1)].Should().Be(3);
        load.GetPoints().Should().Equal(originalLoad);
        solar.GetPoints().Should().Equal(originalSolar);
    }

    [Fact]
    public void SortedArrayOperators_ShouldPreserveExplicitPoints()
    {
        var left = new SortedArrayTimeSeries<double>(Period.Hour) { [Hour(0)] = 12, [Hour(3)] = 9 };
        var right = new SortedArrayTimeSeries<double>(Period.Hour) { [Hour(0)] = 4, [Hour(2)] = 7 };

        AssertSparse(left + right, TimeSeriesMath.Add(left, right));
        AssertSparse(left - right, TimeSeriesMath.Subtract(left, right));
        AssertSparse(left * right, TimeSeriesMath.Multiply(left, right));
        AssertSparse(left / right, TimeSeriesMath.Divide(left, right));
        AssertSparse(left + 2d, TimeSeriesMath.Add(left, 2d));
        AssertSparse(left - 2d, TimeSeriesMath.Subtract(left, 2d));
        AssertSparse(left * 2d, TimeSeriesMath.Multiply(left, 2d));
        AssertSparse(left / 2d, TimeSeriesMath.Divide(left, 2d));

        SortedArrayTimeSeries<double> result = (left / right) - 2d;
        result.GetPoints().Should().Equal(new TimeSeriesPoint<double>(Hour(0), 1));
    }

    [Fact]
    public void StepwiseOperators_ShouldPreserveLogicalRangeAndChangePoints()
    {
        var left = new StepwiseTimeSeries<double>(Period.Hour, Hour(0), Hour(6), 12);
        var right = new StepwiseTimeSeries<double>(Period.Hour, Hour(1), Hour(5), 4);
        left.SetSegment(Hour(2), Hour(4), 9);

        AssertStepwise(left + right, TimeSeriesMath.Add(left, right));
        AssertStepwise(left - right, TimeSeriesMath.Subtract(left, right));
        AssertStepwise(left * right, TimeSeriesMath.Multiply(left, right));
        AssertStepwise(left / right, TimeSeriesMath.Divide(left, right));
        AssertStepwise(left + 2d, TimeSeriesMath.Add(left, 2d));
        AssertStepwise(left - 2d, TimeSeriesMath.Subtract(left, 2d));
        AssertStepwise(left * 2d, TimeSeriesMath.Multiply(left, 2d));
        AssertStepwise(left / 2d, TimeSeriesMath.Divide(left, 2d));

        StepwiseTimeSeries<double> result = (left - right) - 2d;
        result[Hour(3)].Should().Be(3);
    }

    [Fact]
    public void MixedOperators_ShouldRespectOperandOrderAndSparseGaps()
    {
        var slots = new SlotTimeSeries<double>(Period.Hour) { [Hour(0)] = 12, [Hour(3)] = 6 };
        var sorted = new SortedArrayTimeSeries<double>(Period.Hour) { [Hour(0)] = 3, [Hour(2)] = 5 };
        var steps = new StepwiseTimeSeries<double>(Period.Hour, Hour(0), Hour(2), 2);

        AssertSparse(slots + sorted, TimeSeriesMath.Add(slots, sorted));
        AssertSparse(slots - sorted, TimeSeriesMath.Subtract(slots, sorted));
        AssertSparse(slots * sorted, TimeSeriesMath.Multiply(slots, sorted));
        AssertSparse(slots / sorted, TimeSeriesMath.Divide(slots, sorted));

        AssertSparse(sorted + slots, TimeSeriesMath.Add(sorted, slots));
        AssertSparse(sorted - slots, TimeSeriesMath.Subtract(sorted, slots));
        AssertSparse(sorted * slots, TimeSeriesMath.Multiply(sorted, slots));
        AssertSparse(sorted / slots, TimeSeriesMath.Divide(sorted, slots));

        AssertSparse(slots + steps, TimeSeriesMath.Add(slots, steps));
        AssertSparse(slots - steps, TimeSeriesMath.Subtract(slots, steps));
        AssertSparse(slots * steps, TimeSeriesMath.Multiply(slots, steps));
        AssertSparse(slots / steps, TimeSeriesMath.Divide(slots, steps));

        AssertSparse(steps + slots, TimeSeriesMath.Add(steps, slots));
        AssertSparse(steps - slots, TimeSeriesMath.Subtract(steps, slots));
        AssertSparse(steps * slots, TimeSeriesMath.Multiply(steps, slots));
        AssertSparse(steps / slots, TimeSeriesMath.Divide(steps, slots));

        AssertSparse(sorted + steps, TimeSeriesMath.Add(sorted, steps));
        AssertSparse(sorted - steps, TimeSeriesMath.Subtract(sorted, steps));
        AssertSparse(sorted * steps, TimeSeriesMath.Multiply(sorted, steps));
        AssertSparse(sorted / steps, TimeSeriesMath.Divide(sorted, steps));

        AssertSparse(steps + sorted, TimeSeriesMath.Add(steps, sorted));
        AssertSparse(steps - sorted, TimeSeriesMath.Subtract(steps, sorted));
        AssertSparse(steps * sorted, TimeSeriesMath.Multiply(steps, sorted));
        AssertSparse(steps / sorted, TimeSeriesMath.Divide(steps, sorted));

        IReadOnlySparseTimeSeries<double> mixed = steps - slots;
        TimeSeriesMath.Subtract(mixed, 2d).GetPoints().Should().Equal(new TimeSeriesPoint<double>(Hour(0), -12));
    }

    [Fact]
    public void ScalarSubtraction_ShouldUseSparseCompatibilityForInterfaceInputs()
    {
        IReadOnlySparseTimeSeries<int> series = new SlotTimeSeries<int>(Period.Hour) { [Hour(0)] = 1, [Hour(2)] = 7 };

        var result = TimeSeriesMath.Subtract(series, 3);

        result.Should().BeOfType<SortedArrayTimeSeries<int>>();
        result.GetPoints().Should().Equal(new TimeSeriesPoint<int>(Hour(0), -2), new TimeSeriesPoint<int>(Hour(2), 4));
    }

    [Fact]
    public void Operators_ShouldRejectIncompatiblePeriods()
    {
        var hourly = new SlotTimeSeries<int>(Period.Hour);
        var daily = new SortedArrayTimeSeries<int>(Period.Day);

        Assert.Throws<InvalidOperationException>(() => TimeSeriesMath.Add(hourly, daily));
        Assert.Throws<InvalidOperationException>(() => hourly + daily);
    }

    [Fact]
    public void IntegerDivisionByZero_ShouldThrowForSeriesAndScalar()
    {
        var numerator = new SlotTimeSeries<int>(Period.Hour) { [Hour(0)] = 3 };
        var zero = new SortedArrayTimeSeries<int>(Period.Hour) { [Hour(0)] = 0 };

        Assert.Throws<DivideByZeroException>(() => TimeSeriesMath.Divide(numerator, zero));
        Assert.Throws<DivideByZeroException>(() => numerator / zero);
        Assert.Throws<DivideByZeroException>(() => TimeSeriesMath.Divide(numerator, 0));
        Assert.Throws<DivideByZeroException>(() => numerator / 0);
    }

    [Fact]
    public void FloatingPointDivisionByZero_ShouldPreserveInfinityAndNaN()
    {
        var numerator = new SortedArrayTimeSeries<double>(Period.Hour) { [Hour(0)] = 3, [Hour(1)] = 0 };
        var zero = new StepwiseTimeSeries<double>(Period.Hour, Hour(0), Hour(1), 0);

        var quotient = numerator / zero;
        AssertSparse(quotient, TimeSeriesMath.Divide(numerator, zero));
        AssertSparse(numerator / 0d, TimeSeriesMath.Divide(numerator, 0d));
        quotient[Hour(0)].Should().Be(double.PositiveInfinity);
        double.IsNaN(quotient[Hour(1)]).Should().BeTrue();
    }

    private static void AssertSparse(IReadOnlySparseTimeSeries<double> actual, IReadOnlySparseTimeSeries<double> expected)
    {
        actual.GetType().Should().Be(expected.GetType());
        actual.Period.Should().Be(expected.Period);
        actual.GetPoints().Should().Equal(expected.GetPoints());
    }

    private static void AssertStepwise(StepwiseTimeSeries<double> actual, StepwiseTimeSeries<double> expected)
    {
        actual.Period.Should().Be(expected.Period);
        actual.GetChangePoints().Should().Equal(expected.GetChangePoints());
    }
}
