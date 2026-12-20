using BenchmarkDotNet.Attributes;

namespace Chrono.TimeSeries.Benchmark;

public enum DenseFixedStepImplementation
{
    Slot,
    SortedArray
}

[MemoryDiagnoser]
public class DenseFixedStepBenchmarks
{
    private const Period DenseSourcePeriod = Period.FiveMinutes;
    private const Period AggregationTargetPeriod = Period.Hour;
    private const Period ResampleSourcePeriod = Period.Hour;
    private const Period ResampleTargetPeriod = Period.FiveMinutes;

    private DenseFixedStepBenchmarkData _data = null!;
    private SlotTimeSeries<double> _slotA = null!;
    private SlotTimeSeries<double> _slotB = null!;
    private SortedArrayTimeSeries<double> _sortedArrayA = null!;
    private SortedArrayTimeSeries<double> _sortedArrayB = null!;
    private SlotTimeSeries<double> _slotResample = null!;
    private SortedArrayTimeSeries<double> _sortedArrayResample = null!;

    [Params(
        DenseFixedStepImplementation.Slot,
        DenseFixedStepImplementation.SortedArray)]
    public DenseFixedStepImplementation Implementation { get; set; }

    [Params(1_000, 10_000, 100_000)]
    public int PointCount { get; set; }

    [GlobalSetup]
    public void GlobalSetup()
    {
        _data = DenseFixedStepBenchmarkDataFactory.Create(PointCount);

        _slotA = new SlotTimeSeries<double>(DenseSourcePeriod, AlignMode.Strict, PointCount);
        _slotB = new SlotTimeSeries<double>(DenseSourcePeriod, AlignMode.Strict, PointCount);
        _sortedArrayA = new SortedArrayTimeSeries<double>(DenseSourcePeriod, PointCount);
        _sortedArrayB = new SortedArrayTimeSeries<double>(DenseSourcePeriod, PointCount);
        _slotResample = new SlotTimeSeries<double>(ResampleSourcePeriod, AlignMode.Strict, PointCount);
        _sortedArrayResample = new SortedArrayTimeSeries<double>(ResampleSourcePeriod, PointCount);

        FillSeries(_slotA, _data.OrderedTimestamps, _data.Values, 0d);
        FillSeries(_slotB, _data.OrderedTimestamps, _data.Values, 1d);
        FillSeries(_sortedArrayA, _data.OrderedTimestamps, _data.Values, 0d);
        FillSeries(_sortedArrayB, _data.OrderedTimestamps, _data.Values, 1d);
        FillSeries(_slotResample, _data.ResampleSourceTimestamps, _data.ResampleSourceValues, 0d);
        FillSeries(_sortedArrayResample, _data.ResampleSourceTimestamps, _data.ResampleSourceValues, 0d);
    }

    [Benchmark]
    public int OrderedInsert()
    {
        var series = CreateEmptySeries(PointCount);
        FillSeries(series, _data.OrderedTimestamps, _data.Values, 0d);
        return series.ExplicitPointCount;
    }

    [Benchmark]
    public int RandomInsert()
    {
        var series = CreateEmptySeries(PointCount, preWindowSlotSeries: true);
        FillSeries(series, _data.OrderedTimestamps, _data.Values, _data.RandomInsertIndices, 0d);
        return series.ExplicitPointCount;
    }

    [Benchmark]
    public double OrderedLookup() => SumLookups(ActiveSeriesA(), _data.OrderedTimestamps);

    [Benchmark]
    public double RandomLookup() => SumLookups(ActiveSeriesA(), _data.RandomLookupTimestamps);

    [Benchmark]
    [BenchmarkCategory("SlotWindowResultConstruction")]
    public object ScalarAdd() =>
        Implementation switch
        {
            DenseFixedStepImplementation.Slot => TimeSeriesMath.Add(_slotA, 5d),
            DenseFixedStepImplementation.SortedArray => TimeSeriesMath.Add(_sortedArrayA, 5d),
            _ => throw new NotSupportedException()
        };

    [Benchmark]
    [BenchmarkCategory("SlotWindowResultConstruction")]
    public object ScalarMultiply() =>
        Implementation switch
        {
            DenseFixedStepImplementation.Slot => TimeSeriesMath.Multiply(_slotA, 1.5d),
            DenseFixedStepImplementation.SortedArray => TimeSeriesMath.Multiply(_sortedArrayA, 1.5d),
            _ => throw new NotSupportedException()
        };

    [Benchmark]
    [BenchmarkCategory("SlotWindowResultConstruction")]
    public object BinaryAdd() =>
        Implementation switch
        {
            DenseFixedStepImplementation.Slot => TimeSeriesMath.Add(_slotA, _slotB),
            DenseFixedStepImplementation.SortedArray => TimeSeriesMath.Add(_sortedArrayA, _sortedArrayB),
            _ => throw new NotSupportedException()
        };

    [Benchmark]
    public object BinaryMultiply() =>
        Implementation switch
        {
            DenseFixedStepImplementation.Slot => TimeSeriesMath.Multiply(_slotA, _slotB),
            DenseFixedStepImplementation.SortedArray => TimeSeriesMath.Multiply(_sortedArrayA, _sortedArrayB),
            _ => throw new NotSupportedException()
        };

    [Benchmark]
    public object AggregateSum() =>
        Implementation switch
        {
            DenseFixedStepImplementation.Slot => TimeSeriesAggregation.Sum(_slotA, AggregationTargetPeriod),
            DenseFixedStepImplementation.SortedArray => TimeSeriesAggregation.Sum(_sortedArrayA, AggregationTargetPeriod),
            _ => throw new NotSupportedException()
        };

    [Benchmark]
    public object AggregateAverage() =>
        Implementation switch
        {
            DenseFixedStepImplementation.Slot => TimeSeriesAggregation.Average(_slotA, AggregationTargetPeriod),
            DenseFixedStepImplementation.SortedArray => TimeSeriesAggregation.Average(_sortedArrayA, AggregationTargetPeriod),
            _ => throw new NotSupportedException()
        };

    [Benchmark]
    public object Resample() =>
        Implementation switch
        {
            DenseFixedStepImplementation.Slot => TimeSeriesAggregation.Resample(_slotResample, ResampleTargetPeriod),
            DenseFixedStepImplementation.SortedArray => TimeSeriesAggregation.Resample(_sortedArrayResample, ResampleTargetPeriod),
            _ => throw new NotSupportedException()
        };

    private ISparseTimeSeries<double> ActiveSeriesA() =>
        Implementation switch
        {
            DenseFixedStepImplementation.Slot => _slotA,
            DenseFixedStepImplementation.SortedArray => _sortedArrayA,
            _ => throw new NotSupportedException()
        };

    private ISparseTimeSeries<double> CreateEmptySeries(int capacity, bool preWindowSlotSeries = false)
    {
        ISparseTimeSeries<double> series = Implementation switch
        {
            DenseFixedStepImplementation.Slot => new SlotTimeSeries<double>(DenseSourcePeriod, AlignMode.Strict, capacity),
            DenseFixedStepImplementation.SortedArray => new SortedArrayTimeSeries<double>(DenseSourcePeriod, capacity),
            _ => throw new NotSupportedException()
        };

        if (preWindowSlotSeries && Implementation != DenseFixedStepImplementation.SortedArray)
        {
            series[_data.OrderedTimestamps[0]] = 0d;
            series[_data.OrderedTimestamps[^1]] = 0d;
            series.Clear();
        }

        return series;
    }

    private static void FillSeries(
        ISparseTimeSeries<double> series,
        IReadOnlyList<DateTimeOffset> timestamps,
        IReadOnlyList<double> values,
        double offset)
    {
        for (var i = 0; i < timestamps.Count; i++)
            series[timestamps[i]] = values[i] + offset;
    }

    private static void FillSeries(
        ISparseTimeSeries<double> series,
        IReadOnlyList<DateTimeOffset> timestamps,
        IReadOnlyList<double> values,
        IReadOnlyList<int> indices,
        double offset)
    {
        for (var i = 0; i < indices.Count; i++)
        {
            var index = indices[i];
            series[timestamps[index]] = values[index] + offset;
        }
    }

    private static double SumLookups(
        IReadOnlyTimeSeries<double> series,
        IReadOnlyList<DateTimeOffset> timestamps)
    {
        var sum = 0d;
        for (var i = 0; i < timestamps.Count; i++)
            sum += series[timestamps[i]];

        return sum;
    }
}
