namespace Aion.Verify.Models;

public sealed record VerificationReport(
    EnvironmentMetadata Environment,
    VerificationSelection Selection,
    IReadOnlyList<CheckResult> Checks,
    CheckOutcome OverallOutcome,
    TimeSpan TotalElapsed,
    int ExitCode);
