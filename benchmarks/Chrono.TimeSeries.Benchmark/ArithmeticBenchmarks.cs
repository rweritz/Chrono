using BenchmarkDotNet.Attributes;

namespace Chrono.TimeSeries.Benchmark;

[MemoryDiagnoser]
public class ArithmeticBenchmarks : RegularScenario
{
    [Params("Varying", "Constant", "Alternating", "Gaps50Runs", "LargeRuns")]
    public string Shape { get; set; } = null!;

    [GlobalSetup]
    public void Setup() => Load(Shape);

    [Benchmark] public TimeSeries<double> ScalarAdd() => TimeSeriesMath.Add(Data.Source, 2d);
    [Benchmark] public TimeSeries<double> ScalarSubtract() => TimeSeriesMath.Subtract(Data.Source, 2d);
    [Benchmark] public TimeSeries<double> ScalarMultiply() => TimeSeriesMath.Multiply(Data.Source, 1.5d);
    [Benchmark] public TimeSeries<double> ScalarDivide() => TimeSeriesMath.Divide(Data.Source, 2d);
    [Benchmark] public TimeSeries<double> BinaryAdd() => TimeSeriesMath.Add(Data.Source, Data.Right);
    [Benchmark] public TimeSeries<double> BinarySubtract() => TimeSeriesMath.Subtract(Data.Source, Data.Right);
    [Benchmark] public TimeSeries<double> BinaryMultiply() => TimeSeriesMath.Multiply(Data.Source, Data.Right);
    [Benchmark] public TimeSeries<double> BinaryDivide() => TimeSeriesMath.Divide(Data.Source, Data.Right);
    [Benchmark] public TimeSeries<double> ThrowMatched() =>
        TimeSeriesMath.Add(Data.Source, Data.Right, MissingValuePolicy.Throw);
}
