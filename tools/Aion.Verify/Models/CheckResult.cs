namespace Aion.Verify.Models;

public sealed record CheckResult(
    string Name,
    string Description,
    CheckOutcome Outcome,
    TimeSpan Elapsed,
    CommandRecord? Command,
    TestCounts? Counts,
    string? Summary,
    IReadOnlyList<string> Details,
    IReadOnlyList<string>? KnownFailures = null,
    string? SelectionReason = null,
    MutationMetrics? Mutation = null,
    MutationCheckData? StrykerMutation = null,
    PropertyCheckData? PropertyCheck = null);
