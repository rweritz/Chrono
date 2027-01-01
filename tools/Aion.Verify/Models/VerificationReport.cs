namespace Aion.Verify.Models;

public sealed record AggregateTestCounts(
    int Discovered,
    int Passed,
    int Failed,
    int Skipped,
    int KnownFailures,
    int SuiteCount);

public sealed record VerificationReport(
    EnvironmentMetadata Environment,
    VerificationSelection Selection,
    IReadOnlyList<CheckResult> Checks,
    CheckOutcome OverallOutcome,
    TimeSpan TotalElapsed,
    int ExitCode)
{
    public AggregateTestCounts ComputeTestTotals()
    {
        var discovered = 0;
        var passed = 0;
        var failed = 0;
        var skipped = 0;
        var knownFailures = 0;
        var suiteCount = 0;

        foreach (var check in Checks)
        {
            if (check.Counts is not null)
            {
                suiteCount++;
                discovered += check.Counts.Discovered;
                passed += check.Counts.Passed;
                failed += check.Counts.Failed;
                skipped += check.Counts.Skipped;
            }

            if (check.KnownFailures is { Count: > 0 })
                knownFailures += check.KnownFailures.Count;
        }

        return new AggregateTestCounts(discovered, passed, failed, skipped, knownFailures, suiteCount);
    }

    public IReadOnlyList<CheckResult> GetUnresolvedChecks() =>
        Checks.Where(c => c.Outcome != CheckOutcome.Pass).ToArray();
}
