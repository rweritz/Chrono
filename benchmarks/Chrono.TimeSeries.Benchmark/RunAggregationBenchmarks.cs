using BenchmarkDotNet.Attributes;

namespace Chrono.TimeSeries.Benchmark;

[MemoryDiagnoser]
public class RunAggregationBenchmarks : RegularScenario
{
    [Params(1, 32, 960)]
    public int RunLength { get; set; }

    [Params(Granularity.Hour, Granularity.Day)]
    public Granularity Target { get; set; }

    [GlobalSetup]
    public void Setup() =>
        Data = new ProfileWorkload(new ProfileShape("RunLength", Span: 30 * 96, Run: RunLength), Profile);

    [Benchmark] public TimeSeries<double> Sum() => TimeSeriesAggregation.Sum(Data.Source, Target);
    [Benchmark] public TimeSeries<double> Average() => TimeSeriesAggregation.Average(Data.Source, Target);
    [Benchmark] public TimeSeries<double> Min() => TimeSeriesAggregation.Min(Data.Source, Target);
    [Benchmark] public TimeSeries<double> Max() => TimeSeriesAggregation.Max(Data.Source, Target);
    [Benchmark] public TimeSeries<int> Count() => TimeSeriesAggregation.Count(Data.Source, Target);
}
