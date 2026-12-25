using BenchmarkDotNet.Attributes;

namespace Chrono.TimeSeries.Benchmark;

/// <summary>Includes same-profile controls for all ordered profile pairs.</summary>
[MemoryDiagnoser]
public class MixedProfileBenchmarks : RegularScenario
{
    [Params(TimeSeriesProfile.Performance, TimeSeriesProfile.Balanced, TimeSeriesProfile.MemoryEfficient)]
    public TimeSeriesProfile RightProfile { get; set; }

    [Params("Runs97", "Gaps50Runs")]
    public string Shape { get; set; } = null!;

    private TimeSeries<double> _right = null!;

    [GlobalSetup]
    public void Setup()
    {
        Load(Shape);
        _right = Data.BuildRight(RightProfile, differentMask: true);
    }

    [Benchmark] public TimeSeries<double> BinaryAddIntersection() => TimeSeriesMath.Add(Data.Source, _right);
    [Benchmark] public TimeSeries<double> BinaryAddUnionWithZero() =>
        TimeSeriesMath.Add(Data.Source, _right, MissingValuePolicy.UnionWithZero);
    [Benchmark] public TimeSeries<double> BinaryMultiplyIntersection() => TimeSeriesMath.Multiply(Data.Source, _right);
    [Benchmark] public TimeSeries<double> BinaryMultiplyUnionWithZero() =>
        TimeSeriesMath.Multiply(Data.Source, _right, MissingValuePolicy.UnionWithZero);
}
