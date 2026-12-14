using FluentAssertions;

namespace Chrono.TimeSeries.Test;

public class GenericTimeSeriesTest
{
    [Fact]
    public void SortedArray_ShouldAppendAfterGrowthAndClearWithoutDuplicatingTheLastTimestamp()
    {
        var start = DateTimeOffset.UnixEpoch;
        var series = new SortedArrayTimeSeries<int>(Period.Hour, 0);
        series[start] = 1;
        series[start.AddHours(2)] = 2;
        series[start.AddHours(2).ToOffset(TimeSpan.FromHours(1))] = 3;
        series[start.AddHours(1)] = 2;

        series.GetPoints().Select(point => point.Value).Should().Equal(1, 2, 3);

        series.Clear();
        series[start.AddHours(-1)] = 4;
        series.ExplicitPointCount.Should().Be(1);
        series[start.AddHours(-1)].Should().Be(4);
    }

    [Fact]
    public void SparseContract_ShouldExposeExplicitPointCountAndExplicitPointEnumeration()
    {
        var first = new DateTimeOffset(2022, 2, 6, 5, 5, 0, TimeSpan.Zero);
        var missing = first.AddMinutes(5);
        var last = missing.AddMinutes(5);

        ISparseTimeSeries<int> series = new SortedArrayTimeSeries<int>(Period.FiveMinutes);
        series[first] = 5;
        series[last] = 10;

        series.ExplicitPointCount.Should().Be(2);
        series.TryGetValue(missing, out _).Should().BeFalse();
        series.GetPoints().Select(point => point.Timestamp).Should().Equal(first, last);
    }

    [Fact]
    public void SparseImplementations_ShouldSupportPointLifecycleThroughSparseContract()
    {
        var first = new DateTimeOffset(2022, 2, 6, 5, 0, 0, TimeSpan.Zero);
        var second = first.AddMinutes(5);

        foreach (var series in CreateSparseSeries())
        {
            series[first] = 5;
            series.Set(second, 10);

            series.MinDate.Should().Be(first);
            series.MaxDate.Should().Be(second);
            series.Remove(first).Should().BeTrue();
            series.TryGetValue(first, out _).Should().BeFalse();
            series[second].Should().Be(10);
            series.ExplicitPointCount.Should().Be(1);
        }
    }

    [Fact]
    public void ReadOnlyContract_ShouldExposeExplicitPointBoundsWithoutReplacingStepwiseLogicalRange()
    {
        var sparseFirst = new DateTimeOffset(2022, 2, 6, 5, 0, 0, TimeSpan.Zero);
        var sparseLast = sparseFirst.AddMinutes(10);

        var sparseSeries = new SortedArrayTimeSeries<int>(Period.FiveMinutes);
        sparseSeries[sparseFirst] = 5;
        sparseSeries[sparseLast] = 10;
        IReadOnlyTimeSeries<int> sparse = sparseSeries;

        var logicalStart = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var logicalEnd = logicalStart.AddMinutes(10);
        IBoundedStepwiseTimeSeries<int> stepwise = new StepwiseTimeSeries<int>(Period.FiveMinutes, logicalStart, logicalEnd, 7);
        IReadOnlyTimeSeries<int> commonStepwise = stepwise;

        sparse.MinDate.Should().Be(sparseFirst);
        sparse.MaxDate.Should().Be(sparseLast);
        commonStepwise.MinDate.Should().Be(logicalStart);
        commonStepwise.MaxDate.Should().Be(logicalEnd);
        stepwise.LogicalRangeStart.Should().Be(logicalStart);
        stepwise.LogicalRangeEnd.Should().Be(logicalEnd);
    }

    [Fact]
    public void SparseImplementations_ShouldMaterializeExplicitPointsForEachCoveredSlotViaSegmentWrite()
    {
        var first = new DateTimeOffset(2022, 2, 6, 5, 0, 0, TimeSpan.Zero);
        var second = first.AddMinutes(5);
        var third = first.AddMinutes(10);
        var end = first.AddMinutes(15);

        foreach (var series in CreateSparseSeries())
        {
            series.SetSegment(second, end, 10);

            series.TryGetValue(first, out _).Should().BeFalse();
            series[second].Should().Be(10);
            series[third].Should().Be(10);
            series.TryGetValue(end, out _).Should().BeFalse();
            series.GetPoints().Select(point => point.Timestamp).Should().Equal(second, third);
        }
    }

    [Fact]
    public void SparseSegmentWrite_ShouldPreserveMissingPointsOutsideWrittenSlots()
    {
        var first = new DateTimeOffset(2022, 2, 6, 5, 0, 0, TimeSpan.Zero);
        var second = first.AddMinutes(5);
        var third = first.AddMinutes(10);
        var end = first.AddMinutes(15);
        var after = first.AddMinutes(20);

        foreach (var series in CreateSparseSeries())
        {
            series[after] = 99;

            series.SetSegment(second, end, 10);

            series.TryGetValue(first, out _).Should().BeFalse();
            series.TryGetValue(end, out _).Should().BeFalse();
            series[after].Should().Be(99);
            series.GetPoints().Select(point => point.Timestamp).Should().Equal(second, third, after);
        }
    }

    [Fact]
    public void SortedArrayTimeSeries_ShouldSupportIntDoubleDecimal()
    {
        var t1 = new DateTimeOffset(2022, 2, 6, 5, 0, 0, TimeSpan.FromHours(1));
        var t2 = t1.AddMinutes(5);

        var intSeries = new SortedArrayTimeSeries<int>(Period.FiveMinutes);
        intSeries[t1] = 5;
        intSeries[t2] = 10;

        var doubleSeries = new SortedArrayTimeSeries<double>(Period.FiveMinutes);
        doubleSeries[t1] = 3.0;

        var decimalSeries = new SortedArrayTimeSeries<decimal>(Period.FiveMinutes);
        decimalSeries[t1] = 1.75m;

        intSeries[t1].Should().Be(5);
        intSeries[t2].Should().Be(10);
        doubleSeries[t1].Should().Be(3.0);
        decimalSeries[t1].Should().Be(1.75m);
    }

    [Fact]
    public void FixedSlotTimeSeries_ShouldSupportO1GridAccess()
    {
        var start = new DateTimeOffset(2022, 2, 6, 5, 0, 0, TimeSpan.Zero);
        var t1 = start;
        var t2 = start.AddMinutes(5);
        var t3 = start.AddMinutes(10);

        var series = new FixedSlotTimeSeries<int>(Period.FiveMinutes);
        series[t1] = 1;
        series[t2] = 2;
        series[t3] = 3;

        series[t1].Should().Be(1);
        series[t2].Should().Be(2);
        series[t3].Should().Be(3);
        series.ExplicitPointCount.Should().Be(3);
    }

    [Fact]
    public void SlotAdapters_ShouldPreserveSparseLifecycleWhenWindowExpandsInBothDirections()
    {
        var first = new DateTimeOffset(2022, 2, 6, 5, 0, 0, TimeSpan.Zero);
        var left = first.AddMinutes(-5);
        var missing = first.AddMinutes(5);
        var last = first.AddMinutes(10);
        var right = first.AddMinutes(15);

        foreach (var series in CreateSlotSeries())
        {
            series[first] = 1;
            series[last] = 3;
            series[left] = 4;
            series[right] = 5;

            series.ExplicitPointCount.Should().Be(4);
            series.MinDate.Should().Be(left);
            series.MaxDate.Should().Be(right);
            series.TryGetValue(missing, out _).Should().BeFalse();
            series.GetPoints().Select(point => point.Timestamp).Should().Equal(left, first, last, right);

            series.Remove(left).Should().BeTrue();
            series.Remove(right).Should().BeTrue();
            series.MinDate.Should().Be(first);
            series.MaxDate.Should().Be(last);
            series.ExplicitPointCount.Should().Be(2);

            series.Clear();
            series.ExplicitPointCount.Should().Be(0);
            series.GetPoints().Should().BeEmpty();
            FluentActions.Invoking(() => _ = series.MinDate)
                .Should().Throw<InvalidOperationException>();
        }
    }

    private static ISparseTimeSeries<int>[] CreateSparseSeries() =>
    [
        new SortedArrayTimeSeries<int>(Period.FiveMinutes),
        new FixedSlotTimeSeries<int>(Period.FiveMinutes),
        new DynamicSlotTimeSeries<int>(Period.FiveMinutes)
    ];

    private static ISparseTimeSeries<int>[] CreateSlotSeries() =>
    [
        new FixedSlotTimeSeries<int>(Period.FiveMinutes),
        new DynamicSlotTimeSeries<int>(Period.FiveMinutes)
    ];
}
