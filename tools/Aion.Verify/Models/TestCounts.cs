namespace Aion.Verify.Models;

public sealed record TestCounts(
    int Discovered,
    int Passed,
    int Failed,
    int Skipped);
