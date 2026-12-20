using BenchmarkDotNet.Attributes;

namespace Chrono.TimeSeries.Benchmark;

[MemoryDiagnoser]
public class ArithmeticBenchmarks
{
    private const int Count = 10_000;
    private const Period Grid = Period.FiveMinutes;
    private readonly FixedSlotTimeSeries<double> _dense = new(Grid, Count);
    private readonly FixedSlotTimeSeries<double> _other = new(Grid, Count);
    private readonly DynamicSlotTimeSeries<double> _gapped = new(Grid, capacity: Count);
    private readonly DynamicSlotTimeSeries<double> _shifted = new(Grid, capacity: Count);
    private readonly SortedArrayTimeSeries<double> _sorted = new(Grid, Count);
    private StepwiseTimeSeries<double> _steps = null!;
    private StepwiseTimeSeries<double> _offsetSteps = null!;

    [GlobalSetup]
    public void Setup()
    {
        var start = DateTimeOffset.UnixEpoch;
        var end = start.AddMinutes(5 * (Count - 1));
        _steps = new(Grid, start, end, 2);
        _offsetSteps = new(Grid, start, end, 3);

        for (var i = 0; i < Count; i++)
        {
            var time = start.AddMinutes(5 * i);
            _dense[time] = _sorted[time] = i + 1;
            _other[time] = i + 2;
            if (i % 10 == 0)
                _gapped[time] = i + 1;
            if (i % 10 == 3 || i % 20 == 10)
                _shifted[time] = i + 2;
            if (i % 200 == 0)
            {
                _steps.SetSegment(time, time.AddMinutes(500), 4);
                _offsetSteps.SetSegment(time.AddMinutes(250), time.AddMinutes(750), 5);
            }
        }
    }

    [Benchmark] public object StepwiseAdd() => TimeSeriesMath.Add(_steps, _offsetSteps);
    [Benchmark] public object StepwiseScalar() => TimeSeriesMath.Multiply(_steps, 2d);
    [Benchmark] public object GappedIntersection() => TimeSeriesMath.Add(_gapped, _shifted);
    [Benchmark] public object GappedUnion() => TimeSeriesMath.Subtract(_gapped, _shifted, MissingValuePolicy.UnionWithZero);
    [Benchmark] public object DenseMultiply() => TimeSeriesMath.Multiply(_dense, _other);
    [Benchmark] public object DenseDivide() => TimeSeriesMath.Divide(_dense, _other);
    [Benchmark] public object DenseAdd() => TimeSeriesMath.Add(_dense, _other);
    [Benchmark] public object SortedAdd() => TimeSeriesMath.Add(_sorted, _sorted);
    [Benchmark] public object SortedScalar() => TimeSeriesMath.Multiply(_sorted, 2d);
    [Benchmark] public object SortedSubtract() => TimeSeriesMath.Subtract(_sorted, _sorted);
    [Benchmark] public object InterfaceAdd() => TimeSeriesMath.Add((IReadOnlySparseTimeSeries<double>)_dense, _other);
    [Benchmark] public object InterfaceScalar() => TimeSeriesMath.Add((IReadOnlySparseTimeSeries<double>)_sorted, 2d);
    [Benchmark] public object MixedSlots() => TimeSeriesMath.Add(_dense, _gapped);
    [Benchmark] public object MixedStepwise() => TimeSeriesMath.Subtract(_steps, _sorted);
    [Benchmark] public object MixedSorted() => TimeSeriesMath.Add(_dense, _sorted);

    [Benchmark]
    public object ExplicitSlotResult()
    {
        if (!TimeSeriesMath.TryAddAsDynamicSlotTimeSeries(_dense, _other, out var result))
            throw new InvalidOperationException();
        return result!;
    }
}
