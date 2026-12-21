using BenchmarkDotNet.Attributes;

namespace Chrono.TimeSeries.Benchmark;

[MemoryDiagnoser]
public class RunAggregationBenchmarks
{
    private IBoundedStepwiseTimeSeries<double> _source = null!;

    [Params(1, 2880)]
    public int RunLength { get; set; }

    [Params(Period.Hour, Period.Day)]
    public Period Target { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        const int slots = 30 * 288;
        var start = DateTimeOffset.UnixEpoch;
        _source = new StepwiseTimeSeries<double>(Period.FiveMinutes, start, start.AddMinutes(5 * (slots - 1)), 0);
        for (var i = 0; i < slots; i += RunLength)
            _source.SetSegment(start.AddMinutes(5 * i), start.AddMinutes(5 * (i + RunLength)), (i / RunLength) % 7);
    }

    [Benchmark]
    public IBoundedStepwiseTimeSeries<double> Sum() => TimeSeriesAggregation.Sum(_source, Target);

    [Benchmark]
    public IBoundedStepwiseTimeSeries<int> Count() => TimeSeriesAggregation.Count(_source, Target);
}
