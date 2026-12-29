using BenchmarkDotNet.Attributes;

namespace Chrono.TimeSeries.Benchmark;

[MemoryDiagnoser]
public class DenseFixedStepBenchmarks : RegularScenario
{
    [Params(1_000, 10_000, 100_000)]
    public int PointCount { get; set; }

    [GlobalSetup]
    public void Setup() => Data = new ProfileWorkload(new ProfileShape("Dense", Span: PointCount), Profile);

    [Benchmark] public TimeSeries<double> OrderedInsert() => Data.OrderedInsert();
    [Benchmark] public TimeSeries<double> RandomInsert() => Data.RandomInsert();
    [Benchmark] public double OrderedLookup() => Data.OrderedLookup();
    [Benchmark] public double RandomLookup() => Data.RandomLookup();
    [Benchmark] public double Enumerate() => Data.Enumerate();
    [Benchmark] public TimeSeries<double> ScalarAdd() => TimeSeriesMath.Add(Data.Source, 5d);
    [Benchmark] public TimeSeries<double> ScalarMultiply() => TimeSeriesMath.Multiply(Data.Source, 1.5d);
    [Benchmark] public TimeSeries<double> BinaryAdd() => TimeSeriesMath.Add(Data.Source, Data.Right);
    [Benchmark] public TimeSeries<double> BinaryMultiply() => TimeSeriesMath.Multiply(Data.Source, Data.Right);
    [Benchmark] public TimeSeries<double> AggregateSum() => TimeSeriesAggregation.Sum(Data.Source, Granularity.Hour);
    [Benchmark] public TimeSeries<double> AggregateAverage() => TimeSeriesAggregation.Average(Data.Source, Granularity.Hour);
    [Benchmark] public TimeSeries<double> Resample() => TimeSeriesAggregation.Resample(Data.Source, Granularity.FiveMinutes);
}
