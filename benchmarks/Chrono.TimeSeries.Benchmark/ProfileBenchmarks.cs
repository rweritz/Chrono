using BenchmarkDotNet.Attributes;

namespace Chrono.TimeSeries.Benchmark;

/// <summary>Repeat representative matrix cases with BenchmarkDotNet diagnostics.</summary>
[MemoryDiagnoser]
public class ProfileBenchmarks : RegularScenario
{
    [Params("Varying", "Runs97", "Alternating", "Gaps50", "Wide")]
    public string Shape { get; set; } = null!;

    [GlobalSetup]
    public void Setup() => Load(Shape);

    [Benchmark] public double RandomLookup() => Data.RandomLookup();
    [Benchmark] public double GetRuns() => Data.GetRuns();
    [Benchmark] public TimeSeries<double> BinaryAdd() => TimeSeriesMath.Add(Data.Source, Data.Right);
    [Benchmark] public TimeSeries<double> ScalarMultiply() => TimeSeriesMath.Multiply(Data.Source, 1.5d);
    [Benchmark] public TimeSeries<double> Sum() => TimeSeriesAggregation.Sum(Data.Source, Granularity.Hour);
    [Benchmark] public TimeSeries<double> SegmentFill() => Data.SegmentFill();
}

public abstract class RegularScenario
{
    [Params(TimeSeriesProfile.Performance, TimeSeriesProfile.Balanced, TimeSeriesProfile.MemoryEfficient)]
    public TimeSeriesProfile Profile { get; set; }

    private protected ProfileWorkload Data { get; set; } = null!;

    protected void Load(string name) =>
        Data = new ProfileWorkload(ProfileWorkload.Shapes.Single(s => s.Name == name), Profile);
}
