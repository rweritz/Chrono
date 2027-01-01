using System.Globalization;
using System.Text.Json;
using Aion.Verify.Models;
using Aion.Verify.Reporting;
using FluentAssertions;
using Xunit;

namespace Aion.Verify.Test;

public class ReportParityTest
{
    [Fact]
    public void ConsoleAndJsonFormatters_ShouldAgreeAcrossAllFieldsForStandardReport()
    {
        var report = new VerificationReport(
            Environment: new EnvironmentMetadata(
                Revision: "44ef308a1234567890abcdef1234567890abcdef",
                Branch: "spec-151-ticket-175",
                WorkingChanges: new WorkingTreeStatus(
                    IsGitRepository: true,
                    IsClean: false,
                    ChangedFiles: ["M src/Aion/TimeSeriesMath.cs", "?? tests/Aion.Test/NewTest.cs"]),
                SdkVersion: "10.0.405",
                OsDescription: "Microsoft Windows 10.0.26300 (X64)",
                StartedAtUtc: new DateTimeOffset(2027, 1, 1, 15, 30, 0, TimeSpan.Zero)),
            Selection: new VerificationSelection(
                Mode: "standard",
                ProjectPath: "Aion.slnx",
                Filter: null,
                Reason: "Diff-aware selection from origin/main (4b31af842c): 2 changed file(s); 1 explicit --target path(s)",
                BaseRef: "origin/main",
                MergeBase: "4b31af842c26618893024009b1e1ea2519cf9cac",
                IsMergeBaseVerified: true,
                ChangedFiles: ["src/Aion/TimeSeriesMath.cs", "tests/Aion.Test/NewTest.cs"],
                ExplicitTargets: ["src/Aion/Internal/Storage/SlotWindow.cs"],
                UnmappedFiles: [],
                SelectedChecks:
                [
                    new SelectedCheckReason("build", "Core library change requires fresh Release solution build.", ["src/Aion/TimeSeriesMath.cs"]),
                    new SelectedCheckReason("test:Aion.Test", "Core behavior, FsCheck storage properties, and Lean reference comparisons.", ["src/Aion/TimeSeriesMath.cs", "--target:src/Aion/Internal/Storage/SlotWindow.cs"]),
                    new SelectedCheckReason("test:Aion.EntityFrameworkCore.PostgreSQL.Test", "Dependent PostgreSQL persistence package built on Core.", ["src/Aion/TimeSeriesMath.cs"])
                ],
                Broadened: false),
            Checks:
            [
                new CheckResult(
                    Name: "build",
                    Description: "Release build with CI warning policy (Aion.slnx)",
                    Outcome: CheckOutcome.Pass,
                    Elapsed: TimeSpan.FromMilliseconds(1420),
                    Command: new CommandRecord(
                        "dotnet",
                        ["build", "Aion.slnx", "--no-restore", "-c", "Release"],
                        "C:\\repo",
                        ExitCode: 0,
                        Elapsed: TimeSpan.FromMilliseconds(1420)),
                    Counts: null,
                    Summary: "Release build succeeded.",
                    Details: [],
                    SelectionReason: "Core library change requires fresh Release solution build."),
                new CheckResult(
                    Name: "test:Aion.Test",
                    Description: "Serial Release VSTest (tests/Aion.Test/Aion.Test.csproj)",
                    Outcome: CheckOutcome.Fail,
                    Elapsed: TimeSpan.FromMilliseconds(2350),
                    Command: new CommandRecord(
                        "dotnet",
                        ["test", "tests/Aion.Test/Aion.Test.csproj", "-m:1", "--no-build", "-c", "Release"],
                        "C:\\repo",
                        ExitCode: 1,
                        Elapsed: TimeSpan.FromMilliseconds(2350)),
                    Counts: new TestCounts(Discovered: 1105, Passed: 1103, Failed: 2, Skipped: 0),
                    Summary: "1105 discovered, 1103 passed, 2 failed (2 known/pre-existing, 0 unexpected), 0 skipped.",
                    Details: [],
                    KnownFailures: ["CalendarContractTest.MidnightAndSkippedDates: Windows TZ", "CalendarContractTest.SparseReadersKeepExactLocalClocks: Windows TZ"],
                    SelectionReason: "Core behavior, FsCheck storage properties, and Lean reference comparisons."),
                new CheckResult(
                    Name: "test:Aion.EntityFrameworkCore.PostgreSQL.Test",
                    Description: "Serial Release VSTest (tests/Aion.EntityFrameworkCore.PostgreSQL.Test/Aion.EntityFrameworkCore.PostgreSQL.Test.csproj)",
                    Outcome: CheckOutcome.Blocked,
                    Elapsed: TimeSpan.Zero,
                    Command: null,
                    Counts: null,
                    Summary: "Prerequisite environment variable AION_TEST_POSTGRES is not set.",
                    Details: [],
                    SelectionReason: "Dependent PostgreSQL persistence package built on Core."),
                new CheckResult(
                    Name: "mutation:mutato",
                    Description: "Scoped Mutato mutation check (pending #176)",
                    Outcome: CheckOutcome.NotRun,
                    Elapsed: TimeSpan.Zero,
                    Command: null,
                    Counts: null,
                    Summary: "Pending Mutato 0.9.15 integration (#176).",
                    Details: [],
                    SelectionReason: "Core behavior changed or explicitly targeted.")
            ],
            OverallOutcome: CheckOutcome.Fail,
            TotalElapsed: TimeSpan.FromMilliseconds(3900),
            ExitCode: 1);

        var consoleText = new ConsoleReportFormatter().Format(report);
        var jsonText = new JsonReportFormatter().Format(report);

        using var doc = JsonDocument.Parse(jsonText);
        var root = doc.RootElement;

        // Revision & environment parity
        var revision = root.GetProperty("environment").GetProperty("revision").GetString()!;
        var branch = root.GetProperty("environment").GetProperty("branch").GetString()!;
        revision.Should().Be(report.Environment.Revision);
        branch.Should().Be(report.Environment.Branch);
        consoleText.Should().Contain(revision).And.Contain(branch);

        // Merge base & working changes parity
        var selection = root.GetProperty("selection");
        var baseRef = selection.GetProperty("baseRef").GetString()!;
        var mergeBase = selection.GetProperty("mergeBase").GetString()!;
        selection.GetProperty("isMergeBaseVerified").GetBoolean().Should().BeTrue();
        selection.GetProperty("changedFiles").EnumerateArray().Select(e => e.GetString()).Should().Equal("src/Aion/TimeSeriesMath.cs", "tests/Aion.Test/NewTest.cs");
        selection.GetProperty("explicitTargets").EnumerateArray().Select(e => e.GetString()).Should().Equal("src/Aion/Internal/Storage/SlotWindow.cs");
        consoleText.Should().Contain(baseRef).And.Contain(mergeBase);
        consoleText.Should().Contain("src/Aion/Internal/Storage/SlotWindow.cs");

        // Working tree changes parity
        root.GetProperty("environment").GetProperty("workingChanges").GetProperty("changedFiles")
            .EnumerateArray().Select(e => e.GetString())
            .Should().Equal("M src/Aion/TimeSeriesMath.cs", "?? tests/Aion.Test/NewTest.cs");
        consoleText.Should().Contain("M src/Aion/TimeSeriesMath.cs");

        // Selected scope & reasons parity
        var selectedChecks = selection.GetProperty("selectedChecks").EnumerateArray().ToArray();
        selectedChecks.Should().HaveCount(3);
        foreach (var item in selectedChecks)
        {
            var reason = item.GetProperty("reason").GetString()!;
            consoleText.Should().Contain(reason);
        }

        // Commands, durations, counts, and per-check outcomes parity
        var jsonChecks = root.GetProperty("checks").EnumerateArray().ToArray();
        jsonChecks.Should().HaveCount(4);
        foreach (var check in jsonChecks)
        {
            var name = check.GetProperty("name").GetString()!;
            var outcome = check.GetProperty("outcome").GetString()!;
            var elapsedSec = (check.GetProperty("elapsedMs").GetDouble() / 1000.0).ToString("F3", CultureInfo.InvariantCulture) + "s";
            consoleText.Should().Contain($"[{outcome}] {name} ({elapsedSec})");

            if (check.TryGetProperty("command", out var cmd) && cmd.ValueKind == JsonValueKind.Object)
            {
                consoleText.Should().Contain(cmd.GetProperty("commandLine").GetString()!);
            }
        }

        // Aggregate counts including knownFailures
        var counts = root.GetProperty("counts");
        counts.GetProperty("discovered").GetInt32().Should().Be(1105);
        counts.GetProperty("passed").GetInt32().Should().Be(1103);
        counts.GetProperty("failed").GetInt32().Should().Be(2);
        counts.GetProperty("skipped").GetInt32().Should().Be(0);
        counts.GetProperty("knownFailures").GetInt32().Should().Be(2);
        consoleText.Should().Contain("discovered=1105, passed=1103, failed=2, skipped=0");
        consoleText.Should().Contain("Known fail:  CalendarContractTest.MidnightAndSkippedDates: Windows TZ");

        // Overall verdict, total duration, exit code, and unresolved checks parity
        root.GetProperty("overallOutcome").GetString().Should().Be("FAIL");
        root.GetProperty("exitCode").GetInt32().Should().Be(1);
        root.GetProperty("totalElapsedMs").GetDouble().Should().BeApproximately(3900.0, 0.01);
        consoleText.Should().Contain("Total elapsed:   3.900s");
        consoleText.Should().Contain("Overall: FAIL (exit 1)");

        var unresolved = root.GetProperty("unresolvedChecks").EnumerateArray().ToArray();
        unresolved.Select(u => (u.GetProperty("name").GetString(), u.GetProperty("outcome").GetString()))
            .Should().Equal(
                ("test:Aion.Test", "FAIL"),
                ("test:Aion.EntityFrameworkCore.PostgreSQL.Test", "BLOCKED"),
                ("mutation:mutato", "NOT RUN"));
        consoleText.Should().Contain("Unresolved:");
        consoleText.Should().Contain("[FAIL] test:Aion.Test");
        consoleText.Should().Contain("[BLOCKED] test:Aion.EntityFrameworkCore.PostgreSQL.Test");
        consoleText.Should().Contain("[NOT RUN] mutation:mutato");
    }

    [Fact]
    public void ConsoleAndJsonFormatters_ShouldReportMutationCountsSurvivorsMissedOperatorsAndArtifactsSeparately()
    {
        var mutationData = new MutationCheckData(
            Tool: "Stryker.NET",
            ToolVersion: "5.2.0",
            Advisory: true,
            Counts: new MutationCounts(
                Killed: 6,
                Survived: 1,
                NoCoverage: 1,
                Ignored: 0,
                Timeout: 0,
                CompileErrorInScope: 0,
                CompileErrorProjectWideJson: 30,
                CompileErrorProjectWideConsole: 89,
                ConsoleVsJsonCompileErrorDiscrepancy: 59),
            SelectedSites:
            [
                new MutationSiteRecord(
                    FilePath: "Internal/Operations/NumericSpanOperations.cs",
                    Symbol: "AddOperator<T>",
                    StartOffset: 449,
                    EndOffset: 579,
                    StartLine: 16,
                    EndLine: 17,
                    MutateArgument: "Internal/Operations/NumericSpanOperations.cs{449..579}")
            ],
            ResolvedWrappers: ["src/Aion/TimeSeriesMath.cs -> Internal/Operations/NumericSpanOperations.cs"],
            Survivors:
            [
                new MutationFindingRecord(
                    FilePath: "Internal/Operations/NumericSpanOperations.cs",
                    Line: 17,
                    OperatorName: "AddOperator<T>",
                    Kind: "vector",
                    MutatorName: "Arithmetic mutation",
                    Replacement: "left - right",
                    Status: "Survived")
            ],
            Uncovered:
            [
                new MutationFindingRecord(
                    FilePath: "Internal/Operations/NumericSpanOperations.cs",
                    Line: 38,
                    OperatorName: "DivideOperator<T>",
                    Kind: "vector",
                    MutatorName: "Arithmetic mutation",
                    Replacement: "left * right",
                    Status: "NoCoverage")
            ],
            MissedOperators: ["MultiplyOperator<T> vector (line 31)"],
            Discovery: new MutationDiscoveryRecord(
                IsMatch: true,
                BaselineDiscovered: 1105,
                ToolConsoleDiscovered: 1105,
                ToolJsonDiscovered: 1105,
                TheoryMethodsReconciled: 42,
                Mismatches: []),
            Artifacts: new MutationArtifactPaths(
                OutputDirectory: "artifacts/stryker/run-1/output",
                ConsoleLogPath: "artifacts/stryker/run-1/logs/stryker-console.log",
                JsonReportPath: "artifacts/stryker/run-1/output/reports/mutation-report.json",
                HtmlReportPath: "artifacts/stryker/run-1/output/reports/mutation-report.html",
                BaselineTrxPath: "artifacts/stryker/run-1/logs/baseline.trx"));

        var report = new VerificationReport(
            Environment: new EnvironmentMetadata(
                Revision: "9fc56e6",
                Branch: "spec-151-ticket-177",
                WorkingChanges: new WorkingTreeStatus(true, true, []),
                SdkVersion: "10.0.405",
                OsDescription: "Windows",
                StartedAtUtc: new DateTimeOffset(2027, 1, 1, 16, 0, 0, TimeSpan.Zero)),
            Selection: new VerificationSelection("standard", "Aion.slnx", null, "Arithmetic cross-check"),
            Checks:
            [
                new CheckResult(
                    Name: "mutation:stryker",
                    Description: "Advisory Stryker.NET 5.2.0 generic arithmetic cross-check",
                    Outcome: CheckOutcome.Review,
                    Elapsed: TimeSpan.FromSeconds(27.5),
                    Command: null,
                    Counts: null,
                    Summary: "Advisory review: 1 survivor, 1 uncovered site.",
                    Details: [],
                    SelectionReason: "Generic arithmetic operator or wrapper changed.",
                    StrykerMutation: mutationData)
            ],
            OverallOutcome: CheckOutcome.Review,
            TotalElapsed: TimeSpan.FromSeconds(27.5),
            ExitCode: 0);

        var consoleText = new ConsoleReportFormatter().Format(report);
        var jsonText = new JsonReportFormatter().Format(report);

        using var doc = JsonDocument.Parse(jsonText);
        var checkEl = doc.RootElement.GetProperty("checks").EnumerateArray().Single();
        var mutEl = checkEl.GetProperty("mutation");

        mutEl.GetProperty("tool").GetString().Should().Be("Stryker.NET");
        mutEl.GetProperty("toolVersion").GetString().Should().Be("5.2.0");
        mutEl.GetProperty("advisory").GetBoolean().Should().BeTrue();

        var countsEl = mutEl.GetProperty("counts");
        countsEl.GetProperty("killed").GetInt32().Should().Be(6);
        countsEl.GetProperty("survived").GetInt32().Should().Be(1);
        countsEl.GetProperty("noCoverage").GetInt32().Should().Be(1);
        countsEl.GetProperty("compileErrorInScope").GetInt32().Should().Be(0);
        countsEl.GetProperty("compileErrorProjectWideJson").GetInt32().Should().Be(30);
        countsEl.GetProperty("compileErrorProjectWideConsole").GetInt32().Should().Be(89);
        countsEl.GetProperty("consoleVsJsonCompileErrorDiscrepancy").GetInt32().Should().Be(59);

        mutEl.GetProperty("survivors").EnumerateArray().Should().HaveCount(1);
        mutEl.GetProperty("uncovered").EnumerateArray().Should().HaveCount(1);
        mutEl.GetProperty("missedOperators").EnumerateArray().Select(e => e.GetString())
            .Should().Equal("MultiplyOperator<T> vector (line 31)");
        mutEl.GetProperty("artifacts").GetProperty("jsonReportPath").GetString()
            .Should().Be("artifacts/stryker/run-1/output/reports/mutation-report.json");
        mutEl.GetProperty("artifacts").GetProperty("htmlReportPath").GetString()
            .Should().Be("artifacts/stryker/run-1/output/reports/mutation-report.html");
        mutEl.GetProperty("artifacts").GetProperty("consoleLogPath").GetString()
            .Should().Be("artifacts/stryker/run-1/logs/stryker-console.log");

        consoleText.Should().Contain("killed=6, survived=1, noCoverage=1");
        consoleText.Should().Contain("compileErrorInScope=0");
        consoleText.Should().Contain("discrepancy=59");
        consoleText.Should().Contain("Survivors:");
        consoleText.Should().Contain("AddOperator<T>");
        consoleText.Should().Contain("Uncovered:");
        consoleText.Should().Contain("DivideOperator<T>");
        consoleText.Should().Contain("Missed ops:");
        consoleText.Should().Contain("MultiplyOperator<T> vector (line 31)");
        consoleText.Should().Contain("mutation-report.json");
        consoleText.Should().Contain("mutation-report.html");
        consoleText.Should().Contain("stryker-console.log");
    }

    [Fact]
    public void ConsoleAndJsonFormatters_ShouldAgreeOnStructuredMutationMetrics()
    {
        var mutation = new MutationMetrics(
            Killed: 10,
            Survived: 1,
            Uncovered: 2,
            Ignored: 3,
            Invalid: 4,
            CrashOnly: 5,
            Timeout: 6,
            Unverified: 0,
            SelectedSites:
            [
                "src/Aion/Internal/Storage/SlotWindow.cs:115-129 (11 mutants)",
                "src/Aion/Internal/Operations/NumericSpanOperations.cs (0 mutants)"
            ],
            MissingOperators:
            [
                "src/Aion/Internal/Operations/NumericSpanOperations.cs:16-17 (AddOperator<T> scalar/vector '+' not mutated by Mutato 0.9.15)"
            ],
            ArtifactPaths:
            [
                "artifacts/verify-mutation/run-1/mutato-stdout.log",
                "artifacts/verify-mutation/run-1/mutato-report.json",
                "artifacts/verify-mutation/run-1/mutato-report.html"
            ],
            Discovery: new MutationDiscoveryComparison(
                CleanDiscovered: 1105,
                ExpectedMutatoDiscovered: 1095,
                MutatoDiscovered: 1095,
                ExcludedKnownFailureMethods: ["Aion.Contracts.CalendarContractTest.MidnightAndSkippedDates"],
                MissingIdentities: [],
                ExtraIdentities: [],
                Matched: true));

        var report = new VerificationReport(
            Environment: new EnvironmentMetadata(
                Revision: "9fc56e6a1234567890abcdef1234567890abcdef",
                Branch: "spec-151-ticket-176",
                WorkingChanges: new WorkingTreeStatus(true, true, []),
                SdkVersion: "10.0.405",
                OsDescription: "Microsoft Windows 10.0.26300 (X64)",
                StartedAtUtc: new DateTimeOffset(2027, 1, 1, 16, 0, 0, TimeSpan.Zero)),
            Selection: new VerificationSelection(
                Mode: "standard",
                ProjectPath: "Aion.slnx",
                Filter: null,
                Reason: "Scoped Core mutation verification"),
            Checks:
            [
                new CheckResult(
                    Name: "mutation:mutato",
                    Description: "Scoped Mutato 0.9.15 mutation check (src/Aion)",
                    Outcome: CheckOutcome.Review,
                    Elapsed: TimeSpan.FromMilliseconds(10300),
                    Command: null,
                    Counts: null,
                    Summary: "1 survivor(s) and 2 uncovered site(s) require review (no score threshold).",
                    Details: ["Survivor: SlotWindow.cs:118 Comparison (>= -> >)"],
                    SelectionReason: "Core file targeted.",
                    Mutation: mutation)
            ],
            OverallOutcome: CheckOutcome.Review,
            TotalElapsed: TimeSpan.FromMilliseconds(10300),
            ExitCode: 0);

        var consoleText = new ConsoleReportFormatter().Format(report);
        var jsonText = new JsonReportFormatter().Format(report);

        using var doc = JsonDocument.Parse(jsonText);
        var jsonMutation = doc.RootElement
            .GetProperty("checks")[0]
            .GetProperty("mutation");

        jsonMutation.GetProperty("killed").GetInt32().Should().Be(10);
        jsonMutation.GetProperty("survived").GetInt32().Should().Be(1);
        jsonMutation.GetProperty("uncovered").GetInt32().Should().Be(2);
        jsonMutation.GetProperty("ignored").GetInt32().Should().Be(3);
        jsonMutation.GetProperty("invalid").GetInt32().Should().Be(4);
        jsonMutation.GetProperty("crashOnly").GetInt32().Should().Be(5);
        jsonMutation.GetProperty("timeout").GetInt32().Should().Be(6);
        jsonMutation.GetProperty("unverified").GetInt32().Should().Be(0);
        jsonMutation.GetProperty("selectedSites").EnumerateArray().Select(e => e.GetString())
            .Should().Equal(mutation.SelectedSites);
        jsonMutation.GetProperty("missingOperators").EnumerateArray().Select(e => e.GetString())
            .Should().Equal(mutation.MissingOperators);
        jsonMutation.GetProperty("artifactPaths").EnumerateArray().Select(e => e.GetString())
            .Should().Equal(mutation.ArtifactPaths);
        jsonMutation.GetProperty("discovery").GetProperty("matched").GetBoolean().Should().BeTrue();
        jsonMutation.GetProperty("discovery").GetProperty("cleanDiscovered").GetInt32().Should().Be(1105);
        jsonMutation.GetProperty("discovery").GetProperty("mutatoDiscovered").GetInt32().Should().Be(1095);

        consoleText.Should().Contain("killed=10, survived=1, uncovered=2, ignored=3, invalid=4, crashOnly=5, timeout=6");
        consoleText.Should().Contain("src/Aion/Internal/Storage/SlotWindow.cs:115-129 (11 mutants)");
        consoleText.Should().Contain("AddOperator<T> scalar/vector '+' not mutated by Mutato 0.9.15");
        consoleText.Should().Contain("artifacts/verify-mutation/run-1/mutato-report.json");
        consoleText.Should().Contain("artifacts/verify-mutation/run-1/mutato-report.html");
        consoleText.Should().Contain("1095/1095");
    }
}
