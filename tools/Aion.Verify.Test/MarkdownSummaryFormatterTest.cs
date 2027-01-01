using Aion.Verify.Models;
using Aion.Verify.Reporting;
using FluentAssertions;
using Xunit;

namespace Aion.Verify.Test;

public sealed class MarkdownSummaryFormatterTest
{
    private readonly MarkdownSummaryFormatter _formatter = new();

    [Fact]
    public void Format_WithMutatoAndStrykerFindings_ShouldIncludeScopeTimingsDiscoveryFindingsLimitationsAndUnresolved()
    {
        var report = new VerificationReport(
            Environment: new EnvironmentMetadata(
                Revision: "abc1234",
                Branch: "feature/advisory",
                WorkingChanges: new WorkingTreeStatus(true, true, []),
                SdkVersion: "10.0.100",
                OsDescription: "Linux 6.8",
                StartedAtUtc: new DateTimeOffset(2026, 4, 20, 12, 0, 0, TimeSpan.Zero)),
            Selection: new VerificationSelection(
                Mode: "mutation",
                ProjectPath: null,
                Filter: null,
                BaseRef: "origin/main",
                MergeBase: "deadbeef",
                IsMergeBaseVerified: true,
                ChangedFiles: ["src/Aion/Internal/Storage/SlotWindow.cs", "src/Aion/TimeSeriesMath.cs"],
                ExplicitTargets: ["src/Aion/Internal/Storage/SlotWindow.cs:115-129"],
                Reason: "Scoped advisory mutation run against verified merge base."),
            Checks:
            [
                new CheckResult(
                    Name: "baseline:Aion.Test",
                    Description: "Isolated clean Release VSTest TRX baseline for tests/Aion.Test/Aion.Test.csproj",
                    Outcome: CheckOutcome.Pass,
                    Elapsed: TimeSpan.FromSeconds(14.2),
                    Command: new CommandRecord("dotnet", ["test", "tests/Aion.Test/Aion.Test.csproj"], @"C:\stage", 0, TimeSpan.FromSeconds(14.2)),
                    Counts: new TestCounts(500, 500, 0, 0),
                    Summary: "Clean baseline passed (500/500 tests).",
                    Details: ["TRX: artifacts/mutation-advisory/baseline/aion-test-baseline.trx"]),
                new CheckResult(
                    Name: "mutation:mutato",
                    Description: "Advisory Mutato 0.9.15 mutation check",
                    Outcome: CheckOutcome.Review,
                    Elapsed: TimeSpan.FromSeconds(38.5),
                    Command: new CommandRecord("dotnet", ["tool", "run", "mutato"], @"C:\stage", 0, TimeSpan.FromSeconds(38.5)),
                    Counts: null,
                    Summary: "1 survivor requires advisory review.",
                    Details: ["[Survived] Arithmetic src/Aion/Internal/Storage/SlotWindow.cs:121"],
                    Mutation: new MutationMetrics(
                        Killed: 12,
                        Survived: 1,
                        Uncovered: 2,
                        Ignored: 3,
                        Invalid: 1,
                        CrashOnly: 1,
                        Timeout: 0,
                        Unverified: 0,
                        SelectedSites: ["src/Aion/Internal/Storage/SlotWindow.cs:115-129"],
                        MissingOperators: [],
                        ArtifactPaths:
                        [
                            "artifacts/mutation-advisory/mutato/mutato-report.json",
                            "artifacts/mutation-advisory/mutato/mutato-report.html"
                        ],
                        Discovery: new MutationDiscoveryComparison(
                            CleanDiscovered: 500,
                            ExpectedMutatoDiscovered: 500,
                            MutatoDiscovered: 500,
                            ExcludedKnownFailureMethods: [],
                            MissingIdentities: [],
                            ExtraIdentities: [],
                            Matched: true))),
                new CheckResult(
                    Name: "mutation:stryker",
                    Description: "Advisory Stryker.NET 5.2.0 generic arithmetic cross-check",
                    Outcome: CheckOutcome.Pass,
                    Elapsed: TimeSpan.FromSeconds(42.1),
                    Command: new CommandRecord("dotnet", ["tool", "run", "dotnet-stryker"], @"C:\stage", 0, TimeSpan.FromSeconds(42.1)),
                    Counts: null,
                    Summary: "All 8 generic arithmetic mutants killed.",
                    Details: [],
                    StrykerMutation: new MutationCheckData(
                        Tool: "Stryker.NET",
                        ToolVersion: "5.2.0",
                        Advisory: true,
                        Counts: new MutationCounts(
                            Killed: 8,
                            Survived: 0,
                            NoCoverage: 0,
                            Ignored: 1,
                            Timeout: 0,
                            CompileErrorInScope: 0,
                            CompileErrorProjectWideJson: 12,
                            CompileErrorProjectWideConsole: 89,
                            ConsoleVsJsonCompileErrorDiscrepancy: 77),
                        SelectedSites:
                        [
                            new MutationSiteRecord(
                                "src/Aion/Internal/Operations/NumericSpanOperations.cs",
                                "AddOperator<T>",
                                100,
                                200,
                                5,
                                6,
                                "Internal/Operations/NumericSpanOperations.cs{100..200}")
                        ],
                        ResolvedWrappers: ["src/Aion/TimeSeriesMath.cs (delegates to NumericSpanOperations) -> Internal/Operations/NumericSpanOperations.cs"],
                        Survivors: [],
                        Uncovered: [],
                        MissedOperators: [],
                        Discovery: new MutationDiscoveryRecord(
                            IsMatch: true,
                            BaselineDiscovered: 500,
                            ToolConsoleDiscovered: 500,
                            ToolJsonDiscovered: 500,
                            TheoryMethodsReconciled: 120,
                            Mismatches: []),
                        Artifacts: new MutationArtifactPaths(
                            OutputDirectory: "artifacts/mutation-advisory/stryker/output",
                            ConsoleLogPath: "artifacts/mutation-advisory/stryker/logs/stryker-console.log",
                            JsonReportPath: "artifacts/mutation-advisory/stryker/output/reports/mutation-report.json",
                            HtmlReportPath: "artifacts/mutation-advisory/stryker/output/reports/mutation-report.html",
                            BaselineTrxPath: "artifacts/mutation-advisory/stryker/logs/trx/baseline.trx")))
            ],
            OverallOutcome: CheckOutcome.Review,
            TotalElapsed: TimeSpan.FromSeconds(94.8),
            ExitCode: 0);

        var markdown = _formatter.Format(report);

        markdown.Should().Contain("# Advisory Mutation Verification");
        markdown.Should().Contain("REVIEW");
        markdown.Should().Contain("abc1234");
        markdown.Should().Contain("origin/main");
        markdown.Should().Contain("deadbeef");
        markdown.Should().Contain("94.800s");
        markdown.Should().Contain("src/Aion/Internal/Storage/SlotWindow.cs:115-129");
        markdown.Should().Contain("## Discovery Parity");
        markdown.Should().Contain("500/500");
        markdown.Should().Contain("## Mutation Findings");
        markdown.Should().Contain("| Mutato 0.9.15 |");
        markdown.Should().Contain("| Stryker.NET 5.2.0 |");
        markdown.Should().Contain("| 12 |");
        markdown.Should().Contain("AddOperator<T>");
        markdown.Should().Contain("## Limitations");
        markdown.Should().Contain("no mutation score threshold");
        markdown.Should().Contain("## Unresolved Outcomes");
        markdown.Should().Contain("mutation:mutato");
        markdown.Should().Contain("## Artifacts");
        markdown.Should().Contain("mutato-report.html");
        markdown.Should().Contain("mutation-report.html");
    }

    [Fact]
    public void Format_WithEmptyScopeNotRun_ShouldClearlyReportNotRunAndZeroUnresolvedFailures()
    {
        var report = new VerificationReport(
            Environment: new EnvironmentMetadata(
                Revision: "abc1234",
                Branch: "docs/update",
                WorkingChanges: new WorkingTreeStatus(true, true, []),
                SdkVersion: "10.0.100",
                OsDescription: "Linux 6.8",
                StartedAtUtc: new DateTimeOffset(2026, 4, 20, 12, 0, 0, TimeSpan.Zero)),
            Selection: new VerificationSelection(
                Mode: "mutation",
                ProjectPath: null,
                Filter: null,
                BaseRef: "origin/main",
                MergeBase: "deadbeef",
                IsMergeBaseVerified: true,
                ChangedFiles: ["docs/publishing.md"],
                Reason: "No changed production C# files in src/Aion/ and no explicit --target."),
            Checks:
            [
                new CheckResult(
                    Name: "mutation:mutato",
                    Description: "Advisory Mutato 0.9.15 mutation check",
                    Outcome: CheckOutcome.NotRun,
                    Elapsed: TimeSpan.Zero,
                    Command: null,
                    Counts: null,
                    Summary: "No eligible Core production files changed; mutation testing not run.",
                    Details: []),
                new CheckResult(
                    Name: "mutation:stryker",
                    Description: "Advisory Stryker.NET 5.2.0 generic arithmetic cross-check",
                    Outcome: CheckOutcome.NotRun,
                    Elapsed: TimeSpan.Zero,
                    Command: null,
                    Counts: null,
                    Summary: "No generic arithmetic files changed; Stryker cross-check not run.",
                    Details: [])
            ],
            OverallOutcome: CheckOutcome.NotRun,
            TotalElapsed: TimeSpan.FromSeconds(0.25),
            ExitCode: 0);

        var markdown = _formatter.Format(report);

        markdown.Should().Contain("NOT RUN");
        markdown.Should().Contain("docs/publishing.md");
        markdown.Should().Contain("mutation:mutato");
        markdown.Should().Contain("mutation:stryker");
        markdown.Should().Contain("## Unresolved Outcomes");
    }

    [Fact]
    public void Format_WithIncompleteMergeBaseOrDiscoveryMismatch_ShouldSurfaceIncompleteReasonClearly()
    {
        var report = new VerificationReport(
            Environment: new EnvironmentMetadata(
                Revision: "abc1234",
                Branch: "pr-head",
                WorkingChanges: new WorkingTreeStatus(true, true, []),
                SdkVersion: "10.0.100",
                OsDescription: "Linux 6.8",
                StartedAtUtc: new DateTimeOffset(2026, 4, 20, 12, 0, 0, TimeSpan.Zero)),
            Selection: new VerificationSelection(
                Mode: "mutation",
                ProjectPath: null,
                Filter: null,
                BaseRef: "origin/main",
                MergeBase: null,
                IsMergeBaseVerified: false,
                Reason: "Could not verify merge base against origin/main."),
            Checks:
            [
                new CheckResult(
                    Name: "selection",
                    Description: "Merge-base and changed-file discovery",
                    Outcome: CheckOutcome.Incomplete,
                    Elapsed: TimeSpan.FromSeconds(0.1),
                    Command: null,
                    Counts: null,
                    Summary: "Could not verify merge base against origin/main.",
                    Details: ["Ensure git fetch retrieved origin/main (fetch-depth: 0)."])
            ],
            OverallOutcome: CheckOutcome.Incomplete,
            TotalElapsed: TimeSpan.FromSeconds(0.1),
            ExitCode: 1);

        var markdown = _formatter.Format(report);

        markdown.Should().Contain("INCOMPLETE");
        markdown.Should().Contain("unverified");
        markdown.Should().Contain("Could not verify merge base against origin/main.");
        markdown.Should().Contain("## Unresolved Outcomes");
    }
}
