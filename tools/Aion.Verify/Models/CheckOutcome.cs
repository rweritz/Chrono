namespace Aion.Verify.Models;

public enum CheckOutcome
{
    Pass,
    Fail,
    Skipped,
    Blocked,
    Incomplete,
    NotRun,
    Review
}

public static class CheckOutcomeExtensions
{
    public static string ToDisplayString(this CheckOutcome outcome) => outcome switch
    {
        CheckOutcome.Pass => "PASS",
        CheckOutcome.Fail => "FAIL",
        CheckOutcome.Skipped => "SKIPPED",
        CheckOutcome.Blocked => "BLOCKED",
        CheckOutcome.Incomplete => "INCOMPLETE",
        CheckOutcome.NotRun => "NOT RUN",
        CheckOutcome.Review => "REVIEW",
        _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "Unknown check outcome.")
    };
}
