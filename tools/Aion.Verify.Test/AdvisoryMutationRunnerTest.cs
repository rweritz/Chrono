using System.Text.Json;
using Aion.Verify.Execution;
using Aion.Verify.Models;
using Aion.Verify.Modes;
using Aion.Verify.Mutation;
using Aion.Verify.Reporting;
using Aion.Verify.Selection;
using FluentAssertions;
using Xunit;

namespace Aion.Verify.Test;

public sealed class AdvisoryMutationRunnerTest
{
    private const string SampleNumericSpanOps = """
        namespace Aion.Internal.Operations;
        internal static class NumericSpanOperations
        {
            private readonly struct AddOperator<T>
            {
                public T Apply(T left, T right) => left + right;
                public Vector<T> Apply(Vector<T> left, Vector<T> right) => left + right;
            }
            private readonly struct SubtractOperator<T>
            {
                public T Apply(T left, T right) => left - right;
                public Vector<T> Apply(Vector<T> left, Vector<T> right) => left - right;
            }
            private readonly struct MultiplyOperator<T>
            {
                public T Apply(T left, T right) => left * right;
                public Vector<T> Apply(Vector<T> left, Vector<T> right) => left * right;
            }
            private readonly struct DivideOperator<T>
            {
                public T Apply(T left, T right) => left / right;
                public Vector<T> Apply(Vector<T> left, Vector<T> right) => left / right;
            }
        }
        """;

    [Fact]
    public async Task RunAsync_WithEmptyMutationScope_ShouldReturnNotRunWithoutBuilding()
    {
        using var repo = FakeMutationRepo.Create(SampleNumericSpanOps);
        var processRunner = new FakeProcessRunner((_, _, _) => (0, "", ""));
        var sut = CreateRunner(
            processRunner,
            MakeChangeSet(["docs/publishing.md"]));

        var report = await sut.RunAsync(new AdvisoryMutationRequest(
            RepositoryRoot: repo.Root,
            BaseRef: "origin/main",
            ExplicitTargets: [],
            KnownFailures: [],
            OutputDirectory: Path.Combine(repo.Root, "artifacts", "out")));

        report.OverallOutcome.Should().Be(CheckOutcome.NotRun);
        report.ExitCode.Should().Be(0);
        report.Checks.Select(c => c.Name).Should().Equal("mutation:mutato", "mutation:stryker");
        report.Checks.Should().OnlyContain(c => c.Outcome == CheckOutcome.NotRun);
        processRunner.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task RunAsync_WithTestOnlyChangesWithoutTarget_ShouldReturnNotRunWithTargetGuidance()
    {
        using var repo = FakeMutationRepo.Create(SampleNumericSpanOps);
        var processRunner = new FakeProcessRunner((_, _, _) => (0, "", ""));
        var sut = CreateRunner(
            processRunner,
            MakeChangeSet(["tests/Aion.Test/SlotWindowTest.cs"]));

        var report = await sut.RunAsync(new AdvisoryMutationRequest(
            RepositoryRoot: repo.Root,
            BaseRef: "origin/main",
            ExplicitTargets: [],
            KnownFailures: [],
            OutputDirectory: Path.Combine(repo.Root, "artifacts", "out")));

        report.OverallOutcome.Should().Be(CheckOutcome.NotRun);
        report.ExitCode.Should().Be(0);
        report.Checks.Should().Contain(c =>
            c.Name == "mutation:mutato" &&
            c.Outcome == CheckOutcome.NotRun &&
            c.Summary!.Contains("--target", StringComparison.Ordinal));
        processRunner.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task RunAsync_WithTestOnlyChangesAndExplicitCoreTarget_ShouldRunBaselineAndMutatoAndLeaveStrykerNotRun()
    {
        using var repo = FakeMutationRepo.Create(SampleNumericSpanOps);
        var outputDir = Path.Combine(repo.Root, "artifacts", "advisory-out");
        var processRunner = CreateHappyPathProcessRunner(mutatoSurvived: 0);
        var sut = CreateRunner(
            processRunner,
            MakeChangeSet(["tests/Aion.Test/SlotWindowTest.cs"]));

        var report = await sut.RunAsync(new AdvisoryMutationRequest(
            RepositoryRoot: repo.Root,
            BaseRef: "origin/main",
            ExplicitTargets: ["src/Aion/Internal/Storage/SlotWindow.cs:5-8"],
            KnownFailures: [],
            OutputDirectory: outputDir));

        report.OverallOutcome.Should().Be(CheckOutcome.Pass);
        report.ExitCode.Should().Be(0);
        report.Checks.Select(c => c.Name).Should().Equal(
            "baseline:build",
            "baseline:Aion.Test",
            "mutation:mutato",
            "mutation:stryker");
        report.Checks[0].Outcome.Should().Be(CheckOutcome.Pass);
        report.Checks[1].Outcome.Should().Be(CheckOutcome.Pass);
        report.Checks[2].Outcome.Should().Be(CheckOutcome.Pass);
        report.Checks[3].Outcome.Should().Be(CheckOutcome.NotRun);
        File.Exists(Path.Combine(outputDir, "baseline", "build.log")).Should().BeTrue();
        File.Exists(Path.Combine(outputDir, "baseline", "test.log")).Should().BeTrue();
        File.Exists(Path.Combine(outputDir, "baseline", "aion-test-baseline.trx")).Should().BeTrue();
        File.Exists(Path.Combine(outputDir, "mutato", "mutato-report.json")).Should().BeTrue();
        File.Exists(Path.Combine(outputDir, "mutato", "mutato-report.html")).Should().BeTrue();
    }

    [Fact]
    public async Task RunAsync_WithChangedCoreCodeAndSurvivor_ShouldReturnAdvisoryReviewWithExitZero()
    {
        using var repo = FakeMutationRepo.Create(SampleNumericSpanOps);
        var outputDir = Path.Combine(repo.Root, "artifacts", "advisory-review");
        var processRunner = CreateHappyPathProcessRunner(mutatoSurvived: 1);
        var sut = CreateRunner(
            processRunner,
            MakeChangeSet(["src/Aion/Internal/Storage/SlotWindow.cs"]));

        var report = await sut.RunAsync(new AdvisoryMutationRequest(
            RepositoryRoot: repo.Root,
            BaseRef: "origin/main",
            ExplicitTargets: [],
            KnownFailures: [],
            OutputDirectory: outputDir));

        report.OverallOutcome.Should().Be(CheckOutcome.Review);
        report.ExitCode.Should().Be(0);
        report.Checks.Single(c => c.Name == "mutation:mutato").Outcome.Should().Be(CheckOutcome.Review);
        report.Checks.Single(c => c.Name == "mutation:mutato").Mutation!.Survived.Should().Be(1);
    }

    [Fact]
    public async Task RunAsync_WithChangedGenericArithmeticWrapper_ShouldRunBothMutatoAndStrykerAndRetainArtifacts()
    {
        using var repo = FakeMutationRepo.Create(SampleNumericSpanOps);
        var outputDir = Path.Combine(repo.Root, "artifacts", "advisory-arith");
        var processRunner = CreateHappyPathProcessRunner(mutatoSurvived: 0);
        var sut = CreateRunner(
            processRunner,
            MakeChangeSet(["src/Aion/TimeSeriesMath.cs"]));

        var report = await sut.RunAsync(new AdvisoryMutationRequest(
            RepositoryRoot: repo.Root,
            BaseRef: "origin/main",
            ExplicitTargets: [],
            KnownFailures: [],
            OutputDirectory: outputDir));

        report.OverallOutcome.Should().Be(CheckOutcome.Pass);
        report.ExitCode.Should().Be(0);
        report.Checks.Single(c => c.Name == "mutation:mutato").Outcome.Should().Be(CheckOutcome.Pass);
        report.Checks.Single(c => c.Name == "mutation:stryker").Outcome.Should().Be(CheckOutcome.Pass);
        File.Exists(Path.Combine(outputDir, "stryker", "output", "reports", "mutation-report.json")).Should().BeTrue();
        File.Exists(Path.Combine(outputDir, "stryker", "output", "reports", "mutation-report.html")).Should().BeTrue();
        File.Exists(Path.Combine(outputDir, "stryker", "logs", "stryker-console.log")).Should().BeTrue();
    }

    [Fact]
    public async Task RunAsync_WithUnverifiedMergeBase_ShouldReturnIncompleteAndExitOne()
    {
        using var repo = FakeMutationRepo.Create(SampleNumericSpanOps);
        var processRunner = new FakeProcessRunner((_, _, _) => (0, "", ""));
        var sut = CreateRunner(
            processRunner,
            new GitChangeSet("origin/main", null, false, "Could not verify merge base against origin/main.", [], [], [], [], []));

        var report = await sut.RunAsync(new AdvisoryMutationRequest(
            RepositoryRoot: repo.Root,
            BaseRef: "origin/main",
            ExplicitTargets: [],
            KnownFailures: [],
            OutputDirectory: Path.Combine(repo.Root, "artifacts", "out")));

        report.OverallOutcome.Should().Be(CheckOutcome.Incomplete);
        report.ExitCode.Should().Be(1);
        report.Checks.Should().ContainSingle(c => c.Name == "selection" && c.Outcome == CheckOutcome.Incomplete);
        processRunner.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task RunAsync_WhenBaselineBuildFails_ShouldReportFailAndIncompleteMutationAndKeepBuildLog()
    {
        using var repo = FakeMutationRepo.Create(SampleNumericSpanOps);
        var outputDir = Path.Combine(repo.Root, "artifacts", "advisory-buildfail");
        var processRunner = new FakeProcessRunner((_, args, _) =>
        {
            if (args[0] == "build")
                return (1, "error CS1002: ; expected", "");
            return (0, "", "");
        });
        var sut = CreateRunner(
            processRunner,
            MakeChangeSet(["src/Aion/Internal/Storage/SlotWindow.cs"]));

        var report = await sut.RunAsync(new AdvisoryMutationRequest(
            RepositoryRoot: repo.Root,
            BaseRef: "origin/main",
            ExplicitTargets: [],
            KnownFailures: [],
            OutputDirectory: outputDir));

        report.OverallOutcome.Should().Be(CheckOutcome.Fail);
        report.ExitCode.Should().Be(1);
        report.Checks.Single(c => c.Name == "baseline:build").Outcome.Should().Be(CheckOutcome.Fail);
        report.Checks.Single(c => c.Name == "baseline:Aion.Test").Outcome.Should().Be(CheckOutcome.Incomplete);
        report.Checks.Single(c => c.Name == "mutation:mutato").Outcome.Should().Be(CheckOutcome.Incomplete);
        File.Exists(Path.Combine(outputDir, "baseline", "build.log")).Should().BeTrue();
    }

    [Fact]
    public async Task RunAsync_WhenBaselineTrxIsMissing_ShouldReportIncomplete()
    {
        using var repo = FakeMutationRepo.Create(SampleNumericSpanOps);
        var outputDir = Path.Combine(repo.Root, "artifacts", "advisory-missing-trx");
        var processRunner = new FakeProcessRunner((_, args, _) =>
        {
            if (args[0] == "build")
                return (0, "Build succeeded.", "");
            if (args[0] == "test")
                return (0, "Test run finished without TRX.", "");
            return (0, "", "");
        });
        var sut = CreateRunner(
            processRunner,
            MakeChangeSet(["src/Aion/Internal/Storage/SlotWindow.cs"]));

        var report = await sut.RunAsync(new AdvisoryMutationRequest(
            RepositoryRoot: repo.Root,
            BaseRef: "origin/main",
            ExplicitTargets: [],
            KnownFailures: [],
            OutputDirectory: outputDir));

        report.OverallOutcome.Should().Be(CheckOutcome.Incomplete);
        report.ExitCode.Should().Be(1);
        report.Checks.Single(c => c.Name == "baseline:Aion.Test").Outcome.Should().Be(CheckOutcome.Incomplete);
        report.Checks.Single(c => c.Name == "mutation:mutato").Outcome.Should().Be(CheckOutcome.Incomplete);
        File.Exists(Path.Combine(outputDir, "baseline", "test.log")).Should().BeTrue();
    }

    [Fact]
    public async Task RunAsync_WhenOrdinaryBaselineTestFails_ShouldReportFailAndPreserveTrxAndMarkMutationIncomplete()
    {
        using var repo = FakeMutationRepo.Create(SampleNumericSpanOps);
        var outputDir = Path.Combine(repo.Root, "artifacts", "advisory-testfail");
        var processRunner = new FakeProcessRunner((_, args, workDir) =>
        {
            if (args[0] == "build")
                return (0, "Build succeeded.", "");
            if (args[0] == "test")
            {
                WriteTrx(args, workDir, failedCount: 1);
                return (1, "Failed! 1 test failed.", "");
            }
            return (0, "", "");
        });
        var sut = CreateRunner(
            processRunner,
            MakeChangeSet(["src/Aion/Internal/Storage/SlotWindow.cs"]));

        var report = await sut.RunAsync(new AdvisoryMutationRequest(
            RepositoryRoot: repo.Root,
            BaseRef: "origin/main",
            ExplicitTargets: [],
            KnownFailures: [],
            OutputDirectory: outputDir));

        report.OverallOutcome.Should().Be(CheckOutcome.Fail);
        report.ExitCode.Should().Be(1);
        report.Checks.Single(c => c.Name == "baseline:Aion.Test").Outcome.Should().Be(CheckOutcome.Fail);
        report.Checks.Single(c => c.Name == "mutation:mutato").Outcome.Should().Be(CheckOutcome.Incomplete);
        File.Exists(Path.Combine(outputDir, "baseline", "aion-test-baseline.trx")).Should().BeTrue();
    }

    [Fact]
    public async Task RunAsync_WhenMutatoReportIsLost_ShouldReportIncomplete()
    {
        using var repo = FakeMutationRepo.Create(SampleNumericSpanOps);
        var outputDir = Path.Combine(repo.Root, "artifacts", "advisory-lost-report");
        var processRunner = CreateHappyPathProcessRunner(mutatoSurvived: 0, omitMutatoReport: true);
        var sut = CreateRunner(
            processRunner,
            MakeChangeSet(["src/Aion/Internal/Storage/SlotWindow.cs"]));

        var report = await sut.RunAsync(new AdvisoryMutationRequest(
            RepositoryRoot: repo.Root,
            BaseRef: "origin/main",
            ExplicitTargets: [],
            KnownFailures: [],
            OutputDirectory: outputDir));

        report.OverallOutcome.Should().Be(CheckOutcome.Incomplete);
        report.ExitCode.Should().Be(1);
        report.Checks.Single(c => c.Name == "mutation:mutato").Outcome.Should().Be(CheckOutcome.Incomplete);
    }

    [Fact]
    public async Task RunAsync_WhenMutatoDiscoveryMismatches_ShouldReportIncomplete()
    {
        using var repo = FakeMutationRepo.Create(SampleNumericSpanOps);
        var outputDir = Path.Combine(repo.Root, "artifacts", "advisory-discovery-mismatch");
        var processRunner = CreateHappyPathProcessRunner(mutatoSurvived: 0, omitExtraMutatoTest: true);
        var sut = CreateRunner(
            processRunner,
            MakeChangeSet(["src/Aion/Internal/Storage/SlotWindow.cs"]));

        var report = await sut.RunAsync(new AdvisoryMutationRequest(
            RepositoryRoot: repo.Root,
            BaseRef: "origin/main",
            ExplicitTargets: [],
            KnownFailures: [],
            OutputDirectory: outputDir));

        report.OverallOutcome.Should().Be(CheckOutcome.Incomplete);
        report.ExitCode.Should().Be(1);
        var mutato = report.Checks.Single(c => c.Name == "mutation:mutato");
        mutato.Outcome.Should().Be(CheckOutcome.Incomplete);
        mutato.Mutation!.Discovery!.Matched.Should().BeFalse();
    }

    [Fact]
    public async Task RunAsync_WhenMutatoTimesOut_ShouldReportIncompleteAndRetainBaselineAndLogs()
    {
        using var repo = FakeMutationRepo.Create(SampleNumericSpanOps);
        var outputDir = Path.Combine(repo.Root, "artifacts", "advisory-timeout");
        var processRunner = new FakeProcessRunner(async (fileName, args, workDir, ct) =>
        {
            if (fileName == "git" && args.Count > 0 && args[0] == "diff")
                return (0, "+++ b/src/Aion/Internal/Storage/SlotWindow.cs\n@@ -5,4 +5,4 @@\n", "");
            if (args.Contains("--version") && args.Contains("mutato"))
                return (0, "0.9.15", "");
            if (args[0] == "build")
                return (0, "Build succeeded.", "");
            if (args[0] == "test")
            {
                WriteTrx(args, workDir, failedCount: 0);
                return (0, "Passed!", "");
            }
            if (args.Contains("mutato"))
            {
                await Task.Delay(TimeSpan.FromSeconds(10), ct);
                return (0, "", "");
            }
            return (0, "", "");
        });
        var sut = CreateRunner(
            processRunner,
            MakeChangeSet(["src/Aion/Internal/Storage/SlotWindow.cs"]));

        var report = await sut.RunAsync(new AdvisoryMutationRequest(
            RepositoryRoot: repo.Root,
            BaseRef: "origin/main",
            ExplicitTargets: [],
            KnownFailures: [],
            OutputDirectory: outputDir,
            Timeout: TimeSpan.FromMilliseconds(80)));

        report.OverallOutcome.Should().Be(CheckOutcome.Incomplete);
        report.ExitCode.Should().Be(1);
        report.Checks.Single(c => c.Name == "mutation:mutato").Outcome.Should().Be(CheckOutcome.Incomplete);
        File.Exists(Path.Combine(outputDir, "baseline", "aion-test-baseline.trx")).Should().BeTrue();
    }

    [Fact]
    public async Task VerifyApplication_MutationModeWithJsonAndSummary_ShouldWriteMatchingReports()
    {
        using var repo = FakeMutationRepo.Create(SampleNumericSpanOps);
        var outputDir = Path.Combine(repo.Root, "artifacts", "app-out");
        var jsonPath = Path.Combine(outputDir, "verify-report.json");
        var summaryPath = Path.Combine(outputDir, "summary.md");
        var processRunner = CreateHappyPathProcessRunner(mutatoSurvived: 1);
        var gitCollector = new StaticGitChangeCollector(
            MakeChangeSet(["src/Aion/Internal/Storage/SlotWindow.cs"]));
        var envProbe = new StaticEnvironmentProbe();
        var hostEnv = new SystemHostEnvironment();
        var mutatoRunner = new MutatoCheckRunner(processRunner);
        var strykerRunner = new StrykerArithmeticCheckRunner(processRunner);
        var provider = new CompositeMutationCheckProvider(mutatoRunner, strykerRunner);

        var app = new VerifyApplication(
            new FocusedVerificationRunner(processRunner, envProbe),
            new StandardVerificationRunner(processRunner, envProbe, hostEnv, gitCollector, provider),
            new FullVerificationRunner(processRunner, envProbe, hostEnv, provider, gitCollector),
            new ConsoleReportFormatter(),
            new JsonReportFormatter(),
            new AdvisoryMutationRunner(processRunner, envProbe, gitCollector, mutatoRunner, strykerRunner),
            new MarkdownSummaryFormatter());

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var exitCode = await app.RunAsync(
            [
                "mutation",
                "--repo", repo.Root,
                "--base", "origin/main",
                "--mutation-output", outputDir,
                "--json", jsonPath,
                "--summary", summaryPath
            ],
            stdout,
            stderr);

        exitCode.Should().Be(0);
        stderr.ToString().Should().BeEmpty();
        File.Exists(jsonPath).Should().BeTrue();
        File.Exists(summaryPath).Should().BeTrue();

        using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(jsonPath));
        doc.RootElement.GetProperty("overallOutcome").GetString().Should().Be("REVIEW");
        doc.RootElement.GetProperty("selection").GetProperty("mode").GetString().Should().Be("mutation");

        var markdown = await File.ReadAllTextAsync(summaryPath);
        markdown.Should().Contain("# Advisory Mutation Verification");
        markdown.Should().Contain("REVIEW");
        markdown.Should().Contain("mutation:mutato");
    }

    private static GitChangeSet MakeChangeSet(IReadOnlyList<string> committedFiles) =>
        new("origin/main", "abc1234", true, null, committedFiles, [], [], [], committedFiles);

    private static AdvisoryMutationRunner CreateRunner(FakeProcessRunner processRunner, GitChangeSet changeSet) =>
        new(
            processRunner,
            new StaticEnvironmentProbe(),
            new StaticGitChangeCollector(changeSet),
            new MutatoCheckRunner(processRunner),
            new StrykerArithmeticCheckRunner(processRunner));

    private static FakeProcessRunner CreateHappyPathProcessRunner(
        int mutatoSurvived,
        bool omitMutatoReport = false,
        bool omitExtraMutatoTest = false) =>
        new((fileName, args, workDir) =>
        {
            if (fileName == "git" && args.Count > 0 && args[0] == "diff")
            {
                return (0, """
                    +++ b/src/Aion/Internal/Storage/SlotWindow.cs
                    @@ -5,4 +5,4 @@
                    """, "");
            }

            if (args.Contains("--version") && args.Contains("mutato"))
                return (0, "0.9.15", "");

            if (args.Contains("--help") && args.Contains("dotnet-stryker"))
                return (0, "Stryker mutator for .Net", "");

            if (args[0] == "build")
                return (0, "Build succeeded.", "");

            if (args[0] == "test")
            {
                WriteTrx(args, workDir, failedCount: 0);
                return (0, "Passed!", "");
            }

            if (args.Contains("mutato"))
            {
                if (!omitMutatoReport)
                    WriteMutatoReport(args, workDir, mutatoSurvived, omitExtraMutatoTest);
                return (0, "Mutato completed.", "");
            }

            if (args.Contains("dotnet-stryker"))
            {
                WriteStrykerReport(args);
                return (0, "[INF] Number of tests found: 3 for project Aion.csproj.\n", "");
            }

            return (0, "", "");
        });

    private static void WriteTrx(IReadOnlyList<string> args, string workDir, int failedCount)
    {
        var resultsIdx = IndexOf(args, "--results-directory");
        var resultsDir = Path.IsPathRooted(args[resultsIdx + 1])
            ? args[resultsIdx + 1]
            : Path.Combine(workDir, args[resultsIdx + 1]);
        Directory.CreateDirectory(resultsDir);

        var fileName = "baseline.trx";
        var loggerIdx = IndexOf(args, "--logger");
        if (loggerIdx >= 0 && loggerIdx + 1 < args.Count)
        {
            var loggerArg = args[loggerIdx + 1];
            const string marker = "LogFileName=";
            var idx = loggerArg.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
                fileName = loggerArg[(idx + marker.Length)..].Trim('"');
        }

        var outcome3 = failedCount > 0 ? "Failed" : "Passed";
        var passed = failedCount > 0 ? 2 : 3;
        var summaryOutcome = failedCount > 0 ? "Failed" : "Completed";

        var xml = $$"""
            <?xml version="1.0" encoding="utf-8"?>
            <TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
              <Results>
                <UnitTestResult testName="Aion.Test.SlotWindowTest.AddFact" outcome="Passed" />
                <UnitTestResult testName="Aion.Test.SlotWindowTest.RemoveTheory(offset: 0)" outcome="Passed" />
                <UnitTestResult testName="Aion.Test.SlotWindowTest.RemoveTheory(offset: 64)" outcome="{{outcome3}}" />
              </Results>
              <ResultSummary outcome="{{summaryOutcome}}">
                <Counters total="3" executed="3" passed="{{passed}}" failed="{{failedCount}}" error="0" timeout="0" aborted="0" notExecuted="0" />
              </ResultSummary>
            </TestRun>
            """;
        File.WriteAllText(Path.Combine(resultsDir, fileName), xml);
    }

    private static void WriteMutatoReport(IReadOnlyList<string> args, string workDir, int survivedCount, bool omitThirdTest = false)
    {
        var jsonIdx = IndexOf(args, "--json");
        var htmlIdx = IndexOf(args, "--html");
        var jsonPath = args[jsonIdx + 1];
        var htmlPath = args[htmlIdx + 1];
        Directory.CreateDirectory(Path.GetDirectoryName(jsonPath)!);

        var filePath = System.Text.Json.JsonEncodedText.Encode(
            Path.Combine(workDir, "src", "Aion", "Internal", "Storage", "SlotWindow.cs")).ToString();
        var status2 = survivedCount > 0 ? "Survived" : "Killed";
        var thirdTest = omitThirdTest
            ? ""
            : """, { "id": "t3", "name": "Aion.Test.SlotWindowTest.RemoveTheory(offset: 64)" }""";
        var json = $$"""
            {
              "schemaVersion": "1",
              "thresholds": { "high": 80, "low": 60 },
              "files": {
                "{{filePath}}": {
                  "language": "cs",
                  "source": "",
                  "mutants": [
                    {
                      "id": "1",
                      "mutatorName": "Arithmetic",
                      "replacement": "<<",
                      "description": ">> -> <<",
                      "status": "Killed",
                      "location": { "start": { "line": 6, "column": 1 }, "end": { "line": 6, "column": 10 } }
                    },
                    {
                      "id": "2",
                      "mutatorName": "Comparison",
                      "replacement": ">",
                      "description": ">= -> >",
                      "status": "{{status2}}",
                      "location": { "start": { "line": 7, "column": 1 }, "end": { "line": 7, "column": 10 } }
                    }
                  ]
                }
              },
              "testFiles": {
                "tests/Aion.Test/SlotWindowTest.cs": {
                  "tests": [
                    { "id": "t1", "name": "Aion.Test.SlotWindowTest.AddFact" },
                    { "id": "t2", "name": "Aion.Test.SlotWindowTest.RemoveTheory(offset: 0)" }{{thirdTest}}
                  ]
                }
              }
            }
            """;
        File.WriteAllText(jsonPath, json);
        File.WriteAllText(htmlPath, "<html></html>");
    }

    private static void WriteStrykerReport(IReadOnlyList<string> args)
    {
        var outIdx = IndexOf(args, "--output");
        var reportsDir = Path.Combine(args[outIdx + 1], "reports");
        Directory.CreateDirectory(reportsDir);

        const string json = """
            {
              "projectRoot": "C:\\ws\\src\\Aion",
              "schemaVersion": "1",
              "files": {
                "C:\\ws\\src\\Aion\\Internal\\Operations\\NumericSpanOperations.cs": {
                  "mutants": [
                    { "id": "1", "mutatorName": "Arithmetic mutation", "replacement": "left - right", "location": { "start": { "line": 6, "column": 40 }, "end": { "line": 6, "column": 52 } }, "status": "Killed" },
                    { "id": "2", "mutatorName": "Arithmetic mutation", "replacement": "left - right", "location": { "start": { "line": 7, "column": 64 }, "end": { "line": 7, "column": 76 } }, "status": "Killed" },
                    { "id": "3", "mutatorName": "Arithmetic mutation", "replacement": "left + right", "location": { "start": { "line": 11, "column": 40 }, "end": { "line": 11, "column": 52 } }, "status": "Killed" },
                    { "id": "4", "mutatorName": "Arithmetic mutation", "replacement": "left + right", "location": { "start": { "line": 12, "column": 64 }, "end": { "line": 12, "column": 76 } }, "status": "Killed" },
                    { "id": "5", "mutatorName": "Arithmetic mutation", "replacement": "left / right", "location": { "start": { "line": 16, "column": 40 }, "end": { "line": 16, "column": 52 } }, "status": "Killed" },
                    { "id": "6", "mutatorName": "Arithmetic mutation", "replacement": "left / right", "location": { "start": { "line": 17, "column": 64 }, "end": { "line": 17, "column": 76 } }, "status": "Killed" },
                    { "id": "7", "mutatorName": "Arithmetic mutation", "replacement": "left * right", "location": { "start": { "line": 21, "column": 40 }, "end": { "line": 21, "column": 52 } }, "status": "Killed" },
                    { "id": "8", "mutatorName": "Arithmetic mutation", "replacement": "left * right", "location": { "start": { "line": 22, "column": 64 }, "end": { "line": 22, "column": 76 } }, "status": "Killed" }
                  ]
                }
              },
              "testFiles": {
                "C:\\ws\\tests\\Aion.Test\\SlotWindowTest.cs": {
                  "tests": [
                    { "id": "t1", "name": "Aion.Test.SlotWindowTest.AddFact" },
                    { "id": "t2", "name": "Aion.Test.SlotWindowTest.RemoveTheory" },
                    { "id": "t3", "name": "Aion.Test.SlotWindowTest.RemoveTheory" }
                  ]
                }
              }
            }
            """;
        File.WriteAllText(Path.Combine(reportsDir, "mutation-report.json"), json);
        File.WriteAllText(Path.Combine(reportsDir, "mutation-report.html"), "<html></html>");
    }

    private static int IndexOf(IReadOnlyList<string> args, string option)
    {
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] == option)
                return i;
        }

        return -1;
    }

    private sealed class StaticEnvironmentProbe : IEnvironmentProbe
    {
        public Task<EnvironmentMetadata> ProbeAsync(string repositoryRoot, CancellationToken cancellationToken = default) =>
            Task.FromResult(new EnvironmentMetadata(
                Revision: "head1234",
                Branch: "pr-branch",
                WorkingChanges: new WorkingTreeStatus(true, true, []),
                SdkVersion: "10.0.100",
                OsDescription: "TestOS",
                StartedAtUtc: new DateTimeOffset(2026, 4, 20, 12, 0, 0, TimeSpan.Zero)));
    }

    private sealed class StaticGitChangeCollector(GitChangeSet changeSet) : IGitChangeCollector
    {
        public Task<GitChangeSet> CollectAsync(string repositoryRoot, string? baseRef, CancellationToken cancellationToken = default) =>
            Task.FromResult(changeSet);
    }

    private sealed class FakeProcessRunner : IProcessRunner
    {
        private readonly Func<string, IReadOnlyList<string>, string, CancellationToken, Task<(int ExitCode, string StdOut, string StdErr)>> _handler;

        public FakeProcessRunner(Func<string, IReadOnlyList<string>, string, (int ExitCode, string StdOut, string StdErr)> syncHandler)
            : this((f, a, w, _) => Task.FromResult(syncHandler(f, a, w)))
        {
        }

        public FakeProcessRunner(Func<string, IReadOnlyList<string>, string, CancellationToken, Task<(int ExitCode, string StdOut, string StdErr)>> asyncHandler)
        {
            _handler = asyncHandler;
        }

        public List<(string FileName, IReadOnlyList<string> Arguments, string WorkingDirectory)> Calls { get; } = [];

        public async Task<ProcessExecutionResult> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            string workingDirectory,
            CancellationToken cancellationToken = default)
        {
            Calls.Add((fileName, arguments.ToArray(), workingDirectory));
            var (exitCode, stdOut, stdErr) = await _handler(fileName, arguments, workingDirectory, cancellationToken);
            return new ProcessExecutionResult(
                new CommandRecord(fileName, arguments.ToArray(), workingDirectory, exitCode, TimeSpan.FromMilliseconds(5)),
                stdOut,
                stdErr);
        }
    }

    private sealed class FakeMutationRepo : IDisposable
    {
        public string Root { get; }

        private FakeMutationRepo(string root) => Root = root;

        public static FakeMutationRepo Create(string numericSpanOps)
        {
            var root = Path.Combine(
                AppContext.BaseDirectory,
                "advisory-mutation-tests",
                Guid.NewGuid().ToString("N"));

            Directory.CreateDirectory(Path.Combine(root, ".config"));
            Directory.CreateDirectory(Path.Combine(root, "src", "Aion", "Internal", "Operations"));
            Directory.CreateDirectory(Path.Combine(root, "src", "Aion", "Internal", "Storage"));
            Directory.CreateDirectory(Path.Combine(root, "src", "Aion.Assertions"));
            Directory.CreateDirectory(Path.Combine(root, "tests", "Aion.Test"));
            Directory.CreateDirectory(Path.Combine(root, "tests", "Shared"));
            Directory.CreateDirectory(Path.Combine(root, "verification", "vectors"));

            File.WriteAllText(Path.Combine(root, "Aion.slnx"), "<Solution />");
            File.WriteAllText(Path.Combine(root, "Directory.Build.props"), "<Project />");
            File.WriteAllText(Path.Combine(root, "Directory.Packages.props"), "<Project />");
            File.WriteAllText(Path.Combine(root, "global.json"), "{}");
            File.WriteAllText(Path.Combine(root, "README.md"), "# Aion");
            File.WriteAllText(Path.Combine(root, ".config", "dotnet-tools.json"), """
                {
                  "version": 1,
                  "isRoot": true,
                  "tools": {
                    "mutato": {
                      "version": "0.9.15",
                      "commands": ["mutato"],
                      "rollForward": false
                    },
                    "dotnet-stryker": {
                      "version": "5.2.0",
                      "commands": ["dotnet-stryker"],
                      "rollForward": false
                    }
                  }
                }
                """);
            File.WriteAllText(Path.Combine(root, "src", "Aion", "Aion.csproj"), "<Project />");
            File.WriteAllText(Path.Combine(root, "src", "Aion", "TimeSeriesMath.cs"), """
                namespace Aion;
                public static class TimeSeriesMath
                {
                    public static int Add(int a, int b) => a + b;
                }
                """);
            File.WriteAllText(Path.Combine(root, "src", "Aion", "Internal", "Storage", "SlotWindow.cs"), """
                namespace Aion.Internal.Storage;
                internal sealed class SlotWindow<T>
                {
                    public bool Remove(int index)
                    {
                        var word = index >> 6;
                        return word >= 0;
                    }

                    public SlotWindow<T> Combine<TOp>(SlotWindow<T> other) => this;
                    public SlotWindow<T> Transform<TOp>() => this;
                }
                """);
            File.WriteAllText(Path.Combine(root, "src", "Aion", "Internal", "Operations", "NumericSpanOperations.cs"), numericSpanOps);
            File.WriteAllText(Path.Combine(root, "src", "Aion.Assertions", "Aion.Assertions.csproj"), "<Project />");
            File.WriteAllText(Path.Combine(root, "tests", "Aion.Test", "Aion.Test.csproj"), "<Project />");
            File.WriteAllText(Path.Combine(root, "tests", "Aion.Test", "SlotWindowTest.cs"), "namespace Aion.Test; public class SlotWindowTest {}");

            return new FakeMutationRepo(root);
        }

        public void Dispose()
        {
            if (Directory.Exists(Root))
                Directory.Delete(Root, recursive: true);
        }
    }
}
