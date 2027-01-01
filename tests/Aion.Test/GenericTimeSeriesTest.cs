using FluentAssertions;

namespace Aion.Test;

public class GenericTimeSeriesTest
{
    [Fact]
    public void Irregular_ShouldAppendAfterGrowthAndClearWithoutDuplicatingTheLastTimestamp()
    {
        var start = DateTimeOffset.UnixEpoch;
        var series = TimeSeries<int>.CreateIrregular(capacity: 0);
        series[start] = 1;
        series[start.AddHours(2)] = 2;
        series[start.AddHours(2).ToOffset(TimeSpan.FromHours(1))] = 3;
        series[start.AddHours(1)] = 2;

        series.GetUtcPoints().Select(point => point.Value).Should().Equal(1, 2, 3);

        series.Clear();
        series[start.AddHours(-1)] = 4;
        series.Count.Should().Be(1);
        series[start.AddHours(-1)].Should().Be(4);
    }

    [Fact]
    public void Gaps_ShouldBeExcludedFromCountAndEnumeration()
    {
        var first = new DateTimeOffset(2022, 2, 6, 5, 5, 0, TimeSpan.Zero);
        var missing = first.AddMinutes(5);
        var last = missing.AddMinutes(5);

        var series = TimeSeries<int>.Create(Granularity.FiveMinutes);
        series[first] = 5;
        series[last] = 10;

        IReadOnlyTimeSeries<int> view = series;
        view.Count.Should().Be(2);
        view.MinDate.Should().Be(first);
        view.MaxDate.Should().Be(last);
        view.TryGetValue(missing, out _).Should().BeFalse();
        view.GetUtcPoints().Select(point => point.Timestamp).Should().Equal(first, last);
    }

    [Fact]
    public void Profiles_ShouldSupportPointLifecycle()
    {
        var first = new DateTimeOffset(2022, 2, 6, 5, 0, 0, TimeSpan.Zero);
        var second = first.AddMinutes(5);

        foreach (var series in CreateSeries())
        {
            series[first] = 5;
            series.Set(second, 10);

            series.MinDate.Should().Be(first);
            series.MaxDate.Should().Be(second);
            series.Remove(first).Should().BeTrue();
            series.TryGetValue(first, out _).Should().BeFalse();
            series[second].Should().Be(10);
            series.Count.Should().Be(1);
        }
    }

    [Fact]
    public void SegmentWrite_ShouldExposeEachCoveredSlot()
    {
        var first = new DateTimeOffset(2022, 2, 6, 5, 0, 0, TimeSpan.Zero);
        var second = first.AddMinutes(5);
        var third = first.AddMinutes(10);
        var end = first.AddMinutes(15);

        foreach (var series in CreateSeries())
        {
            series.SetSegment(second, end, 10);

            series.TryGetValue(first, out _).Should().BeFalse();
            series[second].Should().Be(10);
            series[third].Should().Be(10);
            series.TryGetValue(end, out _).Should().BeFalse();
            series.GetUtcPoints().Select(point => point.Timestamp).Should().Equal(second, third);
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

        foreach (var series in CreateSeries())
        {
            series[after] = 99;

            series.SetSegment(second, end, 10);

            series.TryGetValue(first, out _).Should().BeFalse();
            series.TryGetValue(end, out _).Should().BeFalse();
            series[after].Should().Be(99);
            series.GetUtcPoints().Select(point => point.Timestamp).Should().Equal(second, third, after);
        }
    }

    [Fact]
    public void Series_ShouldSupportIntDoubleDecimal()
    {
        var t1 = new DateTimeOffset(2022, 2, 6, 5, 0, 0, TimeSpan.FromHours(1));
        var t2 = t1.AddMinutes(5);

        var intSeries = TimeSeries<int>.Create(Granularity.FiveMinutes);
        intSeries[t1] = 5;
        intSeries[t2] = 10;

        var doubleSeries = TimeSeries<double>.Create(Granularity.FiveMinutes);
        doubleSeries[t1] = 3.0;

        var decimalSeries = TimeSeries<decimal>.Create(Granularity.FiveMinutes);
        decimalSeries[t1] = 1.75m;

        intSeries[t1].Should().Be(5);
        intSeries[t2].Should().Be(10);
        doubleSeries[t1].Should().Be(3.0);
        decimalSeries[t1].Should().Be(1.75m);
    }

    [Fact]
    public void GridAccess_ShouldReturnOnlyRequestedValues()
    {
        var start = new DateTimeOffset(2022, 2, 6, 5, 0, 0, TimeSpan.Zero);
        var t1 = start;
        var t2 = start.AddMinutes(5);
        var t3 = start.AddMinutes(10);

        var series = TimeSeries<int>.Create(Granularity.FiveMinutes);
        series[t1] = 1;
        series[t2] = 2;
        series[t3] = 3;

        series[t1].Should().Be(1);
        series[t2].Should().Be(2);
        series[t3].Should().Be(3);
        series.Count.Should().Be(3);
    }

    [Fact]
    public void Bounds_ShouldReflectGrowthAndRemovalInBothDirections()
    {
        var first = new DateTimeOffset(2022, 2, 6, 5, 0, 0, TimeSpan.Zero);
        var left = first.AddMinutes(-5);
        var missing = first.AddMinutes(5);
        var last = first.AddMinutes(10);
        var right = first.AddMinutes(15);

        foreach (var series in CreateSeries())
        {
            series[first] = 1;
            series[last] = 3;
            series[left] = 4;
            series[right] = 5;

            series.Count.Should().Be(4);
            series.MinDate.Should().Be(left);
            series.MaxDate.Should().Be(right);
            series.TryGetValue(missing, out _).Should().BeFalse();
            series.GetUtcPoints().Select(point => point.Timestamp).Should().Equal(left, first, last, right);

            series.Remove(left).Should().BeTrue();
            series.Remove(right).Should().BeTrue();
            series.MinDate.Should().Be(first);
            series.MaxDate.Should().Be(last);
            series.Count.Should().Be(2);

            series.Clear();
            series.Count.Should().Be(0);
            series.GetUtcPoints().Should().BeEmpty();
            FluentActions.Invoking(() => _ = series.MinDate)
                .Should().Throw<InvalidOperationException>();
        }
    }

    private static IEnumerable<TimeSeries<int>> CreateSeries() =>
        Enum.GetValues<TimeSeriesProfile>().Select(profile => TimeSeries<int>.Create(Granularity.FiveMinutes, profile));
}
