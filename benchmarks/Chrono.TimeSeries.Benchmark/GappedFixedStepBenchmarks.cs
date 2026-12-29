using BenchmarkDotNet.Attributes;

namespace Chrono.TimeSeries.Benchmark;

[MemoryDiagnoser]
public class GappedFixedStepBenchmarks : RegularScenario
{
    [Params(0.01, 0.1, 0.5, 0.9)]
    public double Occupancy { get; set; }

    [Params(1_000, 10_000, 100_000)]
    public int Span { get; set; }

    [GlobalSetup]
    public void Setup() => Data = new ProfileWorkload(new ProfileShape("Gaps", Span, Occupancy), Profile);

    [Benchmark] public TimeSeries<double> OrderedInsert() => Data.OrderedInsert();
    [Benchmark] public TimeSeries<double> RandomInsert() => Data.RandomInsert();
    [Benchmark] public double HitLookupTryGetValue() => Data.RandomLookup();
    [Benchmark] public double MissLookupTryGetValue() => Data.MissLookup();
    [Benchmark] public double MixedLookupTryGetValue() => Data.MixedLookup();
    [Benchmark] public double GetRuns() => Data.GetRuns();
    [Benchmark] public TimeSeries<double> ScalarMultiply() => TimeSeriesMath.Multiply(Data.Source, 1.5d);
    [Benchmark] public TimeSeries<double> BinaryAddIntersection() => TimeSeriesMath.Add(Data.Source, Data.OtherMask);
    [Benchmark] public TimeSeries<double> BinaryAddUnionWithZero() =>
        TimeSeriesMath.Add(Data.Source, Data.OtherMask, MissingValuePolicy.UnionWithZero);
    [Benchmark] public TimeSeries<double> AggregateSum() => TimeSeriesAggregation.Sum(Data.Source, Granularity.Hour);
    [Benchmark] public TimeSeries<int> AggregateCount() => TimeSeriesAggregation.Count(Data.Source, Granularity.Hour);
    [Benchmark] public TimeSeries<double> Resample() => TimeSeriesAggregation.Resample(Data.Source, Granularity.FiveMinutes);
}
