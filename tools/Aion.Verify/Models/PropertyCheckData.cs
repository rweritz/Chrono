namespace Aion.Verify.Models;

public sealed record PropertyCheckData(
    string Framework,
    string PropertyFilter,
    int SampleCount,
    string RunSeed,
    string? FailingStepSeed,
    int? TestsBeforeFailure,
    int? Shrinks,
    string? MinimizedCounterexample,
    IReadOnlyList<string> ReplayCommands,
    string? TrxPath,
    string? LogPath);
