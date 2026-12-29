using BenchmarkDotNet.Attributes;

namespace Chrono.TimeSeries.Benchmark;

/// <summary>Aligned sparse cases use the same timestamps as the matrix. OffGrid uses arbitrary events.</summary>
[MemoryDiagnoser]
public class SparseIrregularBenchmarks
{
    [Params("Gaps10", "Wide", "Clusters", "OffGrid")]
    public string Shape { get; set; } = null!;

    private ProfileWorkload _data = null!;

    [GlobalSetup]
    public void Setup() =>
        _data = new ProfileWorkload(ProfileWorkload.Shapes.Single(s => s.Name == Shape), profile: null);

    [Benchmark] public TimeSeries<double> OrderedInsert() => _data.OrderedInsert();
    [Benchmark] public TimeSeries<double> RandomInsert() => _data.RandomInsert();
    [Benchmark] public double HitLookupTryGetValue() => _data.RandomLookup();
    [Benchmark] public double MissLookupTryGetValue() => _data.MissLookup();
    [Benchmark] public double MixedLookupTryGetValue() => _data.MixedLookup();
    [Benchmark] public double Enumerate() => _data.Enumerate();
    [Benchmark] public TimeSeries<double> ScalarMultiply() => TimeSeriesMath.Multiply(_data.Source, 1.5d);
    [Benchmark] public TimeSeries<double> BinaryAddIntersection() => TimeSeriesMath.Add(_data.Source, _data.OtherMask);
    [Benchmark] public TimeSeries<double> BinaryAddUnionWithZero() =>
        TimeSeriesMath.Add(_data.Source, _data.OtherMask, MissingValuePolicy.UnionWithZero);
    [Benchmark] public TimeSeries<double> AggregateSum() => TimeSeriesAggregation.Sum(_data.Source, Granularity.Hour);
    [Benchmark] public TimeSeries<int> AggregateCount() => TimeSeriesAggregation.Count(_data.Source, Granularity.Hour);
    [Benchmark] public TimeSeries<double> Resample() => TimeSeriesAggregation.Resample(_data.Source, Granularity.FiveMinutes);
}
