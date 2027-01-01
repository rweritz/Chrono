using Aion.Verify.Models;
using Aion.Verify.Reporting;
using FluentAssertions;
using Xunit;

namespace Aion.Verify.Test;

public class ConsoleReportFormatterTest
{
    [Fact]
    public void CheckOutcomeDisplayNames_ShouldDistinguishAllSevenOutcomes()
    {
        CheckOutcome.Pass.ToDisplayString().Should().Be("PASS");
        CheckOutcome.Fail.ToDisplayString().Should().Be("FAIL");
        CheckOutcome.Skipped.ToDisplayString().Should().Be("SKIPPED");
        CheckOutcome.Blocked.ToDisplayString().Should().Be("BLOCKED");
        CheckOutcome.Incomplete.ToDisplayString().Should().Be("INCOMPLETE");
        CheckOutcome.NotRun.ToDisplayString().Should().Be("NOT RUN");
        CheckOutcome.Review.ToDisplayString().Should().Be("REVIEW");
    }

    [Fact]
    public void Format_ShouldRenderEnvironmentSelectionCommandsTimingsCountsAndOutcomes()
    {
        var report = new VerificationReport(
            Environment: new EnvironmentMetadata(
                Revision: "4b31af842c26618893024009b1e1ea2519cf9cac",
                Branch: "spec-151-ticket-171",
                WorkingChanges: new WorkingTreeStatus(
                    IsGitRepository: true,
                    IsClean: false,
                    ChangedFiles: ["M src/Aion/TimeSeries.cs", "?? tools/Aion.Verify/Program.cs"]),
                SdkVersion: "10.0.405",
                OsDescription: "Microsoft Windows 10.0.26100 (X64)",
                StartedAtUtc: new DateTimeOffset(2027, 1, 1, 14, 0, 0, TimeSpan.Zero)),
            Selection: new VerificationSelection(
                Mode: "focused",
                ProjectPath: "tests/Aion.Test/Aion.Test.csproj",
                Filter: "FullyQualifiedName~LeanReferenceTest"),
            Checks:
            [
                new CheckResult(
                    Name: "build",
                    Description: "Fresh incremental Release build",
                    Outcome: CheckOutcome.Pass,
                    Elapsed: TimeSpan.FromMilliseconds(1250),
                    Command: new CommandRecord(
                        "dotnet",
                        ["build", "tests/Aion.Test/Aion.Test.csproj", "-c", "Release", "--no-restore"],
                        "C:\\repo",
                        ExitCode: 0,
                        Elapsed: TimeSpan.FromMilliseconds(1250)),
                    Counts: null,
                    Summary: "Build succeeded.",
                    Details: []),
                new CheckResult(
                    Name: "test",
                    Description: "Focused VSTest execution",
                    Outcome: CheckOutcome.Pass,
                    Elapsed: TimeSpan.FromMilliseconds(840),
                    Command: new CommandRecord(
                        "dotnet",
                        ["test", "tests/Aion.Test/Aion.Test.csproj", "--no-build", "-c", "Release", "--filter", "FullyQualifiedName~LeanReferenceTest"],
                        "C:\\repo",
                        ExitCode: 0,
                        Elapsed: TimeSpan.FromMilliseconds(840)),
                    Counts: new TestCounts(Discovered: 5, Passed: 5, Failed: 0, Skipped: 0),
                    Summary: "5 discovered, 5 passed, 0 failed, 0 skipped.",
                    Details: []),
                new CheckResult(
                    Name: "unselected-checks",
                    Description: "Checks outside focused scope",
                    Outcome: CheckOutcome.NotRun,
                    Elapsed: TimeSpan.Zero,
                    Command: null,
                    Counts: null,
                    Summary: "Omitted in focused mode.",
                    Details: [])
            ],
            OverallOutcome: CheckOutcome.Pass,
            TotalElapsed: TimeSpan.FromMilliseconds(2150),
            ExitCode: 0);

        var formatter = new ConsoleReportFormatter();
        var text = formatter.Format(report);

        text.Should().Contain("4b31af842c26618893024009b1e1ea2519cf9cac");
        text.Should().Contain("spec-151-ticket-171");
        text.Should().Contain("dirty (2 changes)");
        text.Should().Contain("M src/Aion/TimeSeries.cs");
        text.Should().Contain("10.0.405");
        text.Should().Contain("Microsoft Windows 10.0.26100 (X64)");
        text.Should().Contain("focused");
        text.Should().Contain("tests/Aion.Test/Aion.Test.csproj");
        text.Should().Contain("FullyQualifiedName~LeanReferenceTest");
        text.Should().Contain("[PASS] build");
        text.Should().Contain("[PASS] test");
        text.Should().Contain("[NOT RUN] unselected-checks");
        text.Should().Contain("discovered=5, passed=5, failed=0, skipped=0");
        text.Should().Contain("dotnet build tests/Aion.Test/Aion.Test.csproj -c Release --no-restore");
        text.Should().Contain("Overall: PASS");
    }

    [Fact]
    public void Format_ShouldDistinguishKnownFailuresFromUnexpectedDetailsAndRenderMultiProjectTestTotals()
    {
        var report = new VerificationReport(
            Environment: new EnvironmentMetadata(
                Revision: "8e83d02",
                Branch: "spec-151-ticket-174",
                WorkingChanges: new WorkingTreeStatus(true, true, []),
                SdkVersion: "10.0.405",
                OsDescription: "Microsoft Windows 10.0.26300 (X64)",
                StartedAtUtc: new DateTimeOffset(2027, 1, 1, 15, 0, 0, TimeSpan.Zero)),
            Selection: new VerificationSelection(
                Mode: "full",
                ProjectPath: "Aion.slnx",
                Filter: null,
                Reason: "Complete CI verification independent of git diff"),
            Checks:
            [
                new CheckResult(
                    Name: "test:Aion.Test",
                    Description: "Serial Release VSTest (tests/Aion.Test/Aion.Test.csproj)",
                    Outcome: CheckOutcome.Fail,
                    Elapsed: TimeSpan.FromSeconds(5),
                    Command: null,
                    Counts: new TestCounts(Discovered: 100, Passed: 97, Failed: 3, Skipped: 0),
                    Summary: "100 discovered, 97 passed, 3 failed (2 known/pre-existing, 1 unexpected), 0 skipped.",
                    Details: ["Suite.UnexpectedFail: expected 5"],
                    KnownFailures: ["CalendarTest.WinDstA: Windows tz", "CalendarTest.WinDstB: Windows tz"]),
                new CheckResult(
                    Name: "test:Aion.Assertions.Test",
                    Description: "Serial Release VSTest (tests/Aion.Assertions.Test/Aion.Assertions.Test.csproj)",
                    Outcome: CheckOutcome.Pass,
                    Elapsed: TimeSpan.FromSeconds(2),
                    Command: null,
                    Counts: new TestCounts(Discovered: 40, Passed: 40, Failed: 0, Skipped: 0),
                    Summary: "40 discovered, 40 passed, 0 failed, 0 skipped.",
                    Details: [])
            ],
            OverallOutcome: CheckOutcome.Fail,
            TotalElapsed: TimeSpan.FromSeconds(7),
            ExitCode: 1);

        var formatter = new ConsoleReportFormatter();
        var text = formatter.Format(report);

        text.Should().Contain("Detail:      Suite.UnexpectedFail: expected 5");
        text.Should().Contain("Known fail:  CalendarTest.WinDstA: Windows tz");
        text.Should().Contain("Known fail:  CalendarTest.WinDstB: Windows tz");
        text.Should().Contain("Test totals:     discovered=140, passed=137, failed=3, skipped=0 (2 suites)");
        text.Should().Contain("Overall: FAIL (exit 1)");
    }
}
