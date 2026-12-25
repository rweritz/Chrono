using BenchmarkDotNet.Attributes;

namespace Chrono.TimeSeries.Benchmark;

/// <summary>Isolate edits from building the initial series and restore it between iterations.</summary>
[MemoryDiagnoser]
public class RunBenchmarks : RegularScenario
{
    [Params("Varying", "Runs97", "Gaps50Runs", "LargeRuns")]
    public string Shape { get; set; } = null!;

    [Params("RandomUpdate", "SegmentEdit", "LongSegmentEdit", "RemoveSegment", "Remove",
        "GrowLeft", "GrowRight", "Clear", "Optimize")]
    public string Edit { get; set; } = null!;

    private ProfileMatrix.Operation _operation = null!;

    [GlobalSetup]
    public void Setup()
    {
        Load(Shape);
        _operation = Data.Operations().Single(o => o.Name == Edit);
    }

    [IterationSetup] public void Reset() => _operation.Prepare!();
    [Benchmark] public void Apply() => _operation.Run();
}
