using Aion.Verify.Execution;
using Aion.Verify.Models;
using Aion.Verify.Modes;
using Aion.Verify.Mutation;
using Aion.Verify.Selection;
using FluentAssertions;
using Xunit;

namespace Aion.Verify.Test;

public class StrykerArithmeticCheckRunnerTest
{
    private const string SampleOps = """
        using System.Numerics;
        namespace Aion;
        internal readonly struct AddOperator<T> : INumericOperator<T> where T : struct, INumber<T>
        {
            public T Apply(T left, T right) => left + right;
            public Vector<T> Apply(Vector<T> left, Vector<T> right) => left + right;
            public bool CanVectorize => true;
        }
        internal readonly struct SubtractOperator<T> : INumericOperator<T> where T : struct, INumber<T>
        {
            public T Apply(T left, T right) => left - right;
            public Vector<T> Apply(Vector<T> left, Vector<T> right) => left - right;
            public bool CanVectorize => true;
        }
        internal readonly struct MultiplyOperator<T> : INumericOperator<T> where T : struct, INumber<T>
        {
            public T Apply(T left, T right) => left * right;
            public Vector<T> Apply(Vector<T> left, Vector<T> right) => left * right;
            public bool CanVectorize => true;
        }
        internal readonly struct DivideOperator<T> : INumericOperator<T> where T : struct, INumber<T>
        {
            public T Apply(T left, T right) => left / right;
            public Vector<T> Apply(Vector<T> left, Vector<T> right) => left / right;
            public bool CanVectorize => typeof(T) == typeof(double) || typeof(T) == typeof(float);
        }
        """;

    [Fact]
    public async Task RunAsync_WhenArithmeticScopeIsEmpty_ShouldReturnNotRunWithoutInvokingStryker()
    {
        using var repo = FakeStrykerRepo.Create(SampleOps);
        var runner = new FakeStrykerProcessRunner();
        var sut = new StrykerArithmeticCheckRunner(runner);

        var result = await sut.RunAsync(new StrykerArithmeticRequest(
            RepositoryRoot: repo.Root,
            CandidatePaths: ["src/Aion/PeriodGeometry.cs"],
            IncludeAllOperators: false,
            SelectionReason: "Non-arithmetic change."));

        result.Name.Should().Be("mutation:stryker");
        result.Outcome.Should().Be(CheckOutcome.NotRun);
        result.Summary.Should().Contain("Empty generic arithmetic scope");
        runner.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task RunAsync_WhenStrykerToolIsNotRestored_ShouldReturnBlockedWithRemediation()
    {
        using var repo = FakeStrykerRepo.Create(SampleOps);
        var runner = new FakeStrykerProcessRunner((fileName, args, _) =>
        {
            if (fileName == "dotnet" && args.Contains("dotnet-stryker") && args.Contains("--help"))
                return (1, "", "Run 'dotnet tool restore' to make the 'dotnet-stryker' command available.");
            return (0, "", "");
        });
        var sut = new StrykerArithmeticCheckRunner(runner);

        var result = await sut.RunAsync(new StrykerArithmeticRequest(
            RepositoryRoot: repo.Root,
            CandidatePaths: ["src/Aion/TimeSeriesMath.cs"],
            IncludeAllOperators: false,
            SelectionReason: "TimeSeriesMath changed."));

        result.Outcome.Should().Be(CheckOutcome.Blocked);
        result.Summary.Should().Contain("dotnet tool restore");
    }

    [Fact]
    public async Task RunAsync_WhenAllScalarAndVectorMutationsKilledAndDiscoveryMatches_ShouldPassAndIsolateWorkspace()
    {
        using var repo = FakeStrykerRepo.Create(SampleOps);
        string? observedStrykerWorkDir = null;
        string[]? observedStrykerArgs = null;

        var runner = new FakeStrykerProcessRunner((fileName, args, workDir) =>
        {
            if (args.Contains("--help"))
                return (0, "Stryker mutator for .Net", "");

            if (args[0] == "test")
            {
                WriteBaselineTrx(args, workDir);
                return (0, "Passed!", "");
            }

            if (args.Contains("dotnet-stryker"))
            {
                observedStrykerWorkDir = workDir;
                observedStrykerArgs = args.ToArray();
                WriteStrykerArtifacts(args, BuildAllOperatorsJson(allKilled: true));
                return (0,
                    "[INF] Number of tests found: 3 for project Aion.csproj.\n" +
                    "[INF] 89    mutants got status CompileError. Reason: Mutant caused compile errors\n",
                    "");
            }

            return (0, "", "");
        });

        var sut = new StrykerArithmeticCheckRunner(runner);
        var result = await sut.RunAsync(new StrykerArithmeticRequest(
            RepositoryRoot: repo.Root,
            CandidatePaths: ["src/Aion/TimeSeriesMath.cs"],
            IncludeAllOperators: false,
            SelectionReason: "Wrapper TimeSeriesMath.cs targeted."));

        result.Outcome.Should().Be(CheckOutcome.Pass);
        result.StrykerMutation.Should().NotBeNull();
        result.StrykerMutation!.Counts.Killed.Should().Be(8);
        result.StrykerMutation.Counts.Survived.Should().Be(0);
        result.StrykerMutation.Counts.CompileErrorInScope.Should().Be(0);
        result.StrykerMutation.Counts.CompileErrorProjectWideJson.Should().Be(2);
        result.StrykerMutation.Counts.CompileErrorProjectWideConsole.Should().Be(89);
        result.StrykerMutation.Counts.ConsoleVsJsonCompileErrorDiscrepancy.Should().Be(87);
        result.StrykerMutation.MissedOperators.Should().BeEmpty();
        result.StrykerMutation.ResolvedWrappers.Should().Contain(w => w.Contains("src/Aion/TimeSeriesMath.cs"));
        result.StrykerMutation.Discovery.Should().NotBeNull();
        result.StrykerMutation.Discovery!.IsMatch.Should().BeTrue();
        result.StrykerMutation.Discovery.TheoryMethodsReconciled.Should().Be(1);

        // Verify isolated test context & explicit required Stryker arguments
        observedStrykerWorkDir.Should().NotBeNull();
        observedStrykerWorkDir!.Should().EndWith(Path.Combine("tests", "Aion.Test"));
        observedStrykerWorkDir.Should().NotBe(Path.Combine(repo.Root, "tests", "Aion.Test"));
        observedStrykerArgs.Should().ContainInOrder("--project", "Aion.csproj");
        observedStrykerArgs.Should().ContainInOrder("--test-project", "Aion.Test.csproj");
        observedStrykerArgs.Should().ContainInOrder("--configuration", "Release");
        observedStrykerArgs.Should().ContainInOrder("--concurrency", "2");
        observedStrykerArgs.Should().Contain("--skip-version-check");
        observedStrykerArgs!.Count(a => a == "--mutate").Should().Be(4);

        // Disposable workspace must be deleted after the run, while report/log artifacts are retained.
        Directory.Exists(observedStrykerWorkDir).Should().BeFalse();
        File.Exists(result.StrykerMutation.Artifacts.JsonReportPath).Should().BeTrue();
        File.Exists(result.StrykerMutation.Artifacts.HtmlReportPath).Should().BeTrue();
        File.Exists(result.StrykerMutation.Artifacts.ConsoleLogPath).Should().BeTrue();
        File.Exists(result.StrykerMutation.Artifacts.BaselineTrxPath).Should().BeTrue();

        // Ordinary repo outputs must stay clean.
        Directory.Exists(Path.Combine(repo.Root, "src", "Aion", "bin")).Should().BeFalse();
        Directory.Exists(Path.Combine(repo.Root, "tests", "Aion.Test", "bin")).Should().BeFalse();
    }

    [Fact]
    public async Task RunAsync_WhenArithmeticSurvivorExists_ShouldReturnAdvisoryReviewWithoutScoreThreshold()
    {
        using var repo = FakeStrykerRepo.Create(SampleOps);
        var runner = CreateStandardFakeRunner(BuildAllOperatorsJson(allKilled: false, surviveVectorAdd: true));
        var sut = new StrykerArithmeticCheckRunner(runner);

        var result = await sut.RunAsync(new StrykerArithmeticRequest(
            RepositoryRoot: repo.Root,
            CandidatePaths: ["src/Aion/Internal/Operations/NumericSpanOperations.cs"],
            IncludeAllOperators: false,
            SelectionReason: "NumericSpanOperations.cs changed."));

        result.Outcome.Should().Be(CheckOutcome.Review);
        result.StrykerMutation.Should().NotBeNull();
        result.StrykerMutation!.Advisory.Should().BeTrue();
        result.StrykerMutation.Counts.Survived.Should().Be(1);
        result.StrykerMutation.Survivors.Should().ContainSingle(s => s.OperatorName == "AddOperator<T>" && s.Kind == "vector");
    }

    [Fact]
    public async Task RunAsync_WhenDiscoveryMismatchesBaselineTrx_ShouldReturnIncomplete()
    {
        using var repo = FakeStrykerRepo.Create(SampleOps);
        var runner = CreateStandardFakeRunner(
            BuildAllOperatorsJson(allKilled: true),
            strykerConsoleTestsFound: 2); // baseline TRX has 3!
        var sut = new StrykerArithmeticCheckRunner(runner);

        var result = await sut.RunAsync(new StrykerArithmeticRequest(
            RepositoryRoot: repo.Root,
            CandidatePaths: ["src/Aion/TimeSeriesMath.cs"],
            IncludeAllOperators: false,
            SelectionReason: "TimeSeriesMath.cs changed."));

        result.Outcome.Should().Be(CheckOutcome.Incomplete);
        result.StrykerMutation!.Discovery!.IsMatch.Should().BeFalse();
        result.StrykerMutation.Discovery.Mismatches.Should().NotBeEmpty();
    }

    [Fact]
    public async Task RunAsync_WhenStrykerReportIsMissing_ShouldReturnIncomplete()
    {
        using var repo = FakeStrykerRepo.Create(SampleOps);
        var runner = new FakeStrykerProcessRunner((fileName, args, workDir) =>
        {
            if (args.Contains("--help"))
                return (0, "ok", "");
            if (args[0] == "test")
            {
                WriteBaselineTrx(args, workDir);
                return (0, "Passed!", "");
            }
            return (1, "Stryker crashed before writing report", "boom");
        });

        var sut = new StrykerArithmeticCheckRunner(runner);
        var result = await sut.RunAsync(new StrykerArithmeticRequest(
            RepositoryRoot: repo.Root,
            CandidatePaths: ["src/Aion/TimeSeriesMath.cs"],
            IncludeAllOperators: false,
            SelectionReason: "TimeSeriesMath.cs changed."));

        result.Outcome.Should().Be(CheckOutcome.Incomplete);
        result.Summary.Should().Contain("mutation-report.json");
    }

    [Fact]
    public async Task RunAsync_WhenInvocationExceedsTimeoutCap_ShouldReturnIncomplete()
    {
        using var repo = FakeStrykerRepo.Create(SampleOps);
        var runner = new FakeStrykerProcessRunner(async (fileName, args, workDir, ct) =>
        {
            if (args.Contains("--help"))
                return (0, "ok", "");
            if (args[0] == "test")
            {
                WriteBaselineTrx(args, workDir);
                return (0, "Passed!", "");
            }

            await Task.Delay(TimeSpan.FromSeconds(5), ct);
            return (0, "", "");
        });

        var sut = new StrykerArithmeticCheckRunner(runner, invocationTimeout: TimeSpan.FromMilliseconds(80));
        var result = await sut.RunAsync(new StrykerArithmeticRequest(
            RepositoryRoot: repo.Root,
            CandidatePaths: ["src/Aion/TimeSeriesMath.cs"],
            IncludeAllOperators: false,
            SelectionReason: "TimeSeriesMath.cs changed."));

        result.Outcome.Should().Be(CheckOutcome.Incomplete);
        result.Summary.Should().Contain("timed out");
    }

    [Fact]
    public async Task RunAsync_WhenInScopeCompileErrorOccurs_ShouldReturnIncomplete()
    {
        using var repo = FakeStrykerRepo.Create(SampleOps);
        var runner = CreateStandardFakeRunner(BuildAllOperatorsJson(allKilled: true, inScopeCompileError: true));
        var sut = new StrykerArithmeticCheckRunner(runner);

        var result = await sut.RunAsync(new StrykerArithmeticRequest(
            RepositoryRoot: repo.Root,
            CandidatePaths: ["src/Aion/TimeSeriesMath.cs"],
            IncludeAllOperators: false,
            SelectionReason: "TimeSeriesMath.cs changed."));

        result.Outcome.Should().Be(CheckOutcome.Incomplete);
        result.StrykerMutation!.Counts.CompileErrorInScope.Should().Be(1);
    }

    [Fact]
    public async Task RunAsync_WhenExpectedVectorOperatorIsMissed_ShouldReturnIncompleteWithMissedOperators()
    {
        using var repo = FakeStrykerRepo.Create(SampleOps);
        // Only emit scalar mutant for AddOperator<T>, omitting vector line 6.
        var missingVectorJson = """
            {
              "projectRoot": "C:\\ws\\src\\Aion",
              "schemaVersion": "1",
              "files": {
                "C:\\ws\\src\\Aion\\Internal\\Operations\\NumericSpanOperations.cs": {
                  "mutants": [
                    { "id": "1", "mutatorName": "Arithmetic mutation", "replacement": "left - right", "location": { "start": { "line": 5, "column": 40 }, "end": { "line": 5, "column": 52 } }, "status": "Killed" }
                  ]
                }
              },
              "testFiles": {
                "C:\\ws\\tests\\Aion.Test\\TimeSeriesMathTest.cs": {
                  "tests": [
                    { "id": "t1", "name": "Aion.Test.TimeSeriesMathTest.AddFact" },
                    { "id": "t2", "name": "Aion.Test.TimeSeriesMathTest.AddTheory" },
                    { "id": "t3", "name": "Aion.Test.TimeSeriesMathTest.AddTheory" }
                  ]
                }
              }
            }
            """;
        var runner = CreateStandardFakeRunner(missingVectorJson);
        var sut = new StrykerArithmeticCheckRunner(runner);

        var result = await sut.RunAsync(new StrykerArithmeticRequest(
            RepositoryRoot: repo.Root,
            CandidatePaths: ["src/Aion/Internal/Operations/NumericSpanOperations.cs:AddOperator"],
            IncludeAllOperators: false,
            SelectionReason: "AddOperator targeted."));

        result.Outcome.Should().Be(CheckOutcome.Incomplete);
        result.StrykerMutation!.MissedOperators.Should().Contain(m => m.Contains("AddOperator<T>") && m.Contains("vector"));
    }

    [Fact]
    public async Task CompositeMutationCheckProvider_WithBothRunners_ShouldExecuteMutatoAndStrykerTogether()
    {
        using var repo = FakeStrykerRepo.Create(SampleOps);
        var runner = CreateStandardFakeRunner(BuildAllOperatorsJson(allKilled: true));
        var provider = new CompositeMutationCheckProvider(
            new MutatoCheckRunner(runner),
            new StrykerArithmeticCheckRunner(runner));

        var fullChecks = await provider.RunAsync(new MutationCheckRequest(
            RepositoryRoot: repo.Root,
            ChangedProductionFiles: [],
            ExplicitTargets: [],
            CoreChanged: false,
            GenericArithmeticChanged: true,
            TestOnlyChanges: false,
            IsFullMode: true,
            BuildPassed: true));

        fullChecks.Select(c => c.Name).Should().Equal("mutation:mutato", "mutation:stryker");
        fullChecks[0].Outcome.Should().Be(CheckOutcome.NotRun);
        fullChecks[1].Outcome.Should().Be(CheckOutcome.Pass);
        fullChecks[1].StrykerMutation!.SelectedSites.Should().HaveCount(4);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompositeMutationCheckProvider_WhenBuildFailed_ShouldBlockBothMutationChecksWithoutInvokingEitherTool(bool isFullMode)
    {
        using var repo = FakeStrykerRepo.Create(SampleOps);
        var runner = new FakeStrykerProcessRunner((_, _, _) =>
            throw new InvalidOperationException("No mutation tool should be invoked when the build failed."));
        var provider = new CompositeMutationCheckProvider(
            new MutatoCheckRunner(runner),
            new StrykerArithmeticCheckRunner(runner));

        var checks = await provider.RunAsync(new MutationCheckRequest(
            RepositoryRoot: repo.Root,
            ChangedProductionFiles: isFullMode ? [] : ["src/Aion/TimeSeriesMath.cs"],
            ExplicitTargets: [],
            CoreChanged: !isFullMode,
            GenericArithmeticChanged: true,
            TestOnlyChanges: false,
            IsFullMode: isFullMode,
            BuildPassed: false));

        runner.Calls.Should().BeEmpty();
        checks.Select(c => (c.Name, c.Outcome)).Should().Equal(
            ("mutation:mutato", CheckOutcome.Blocked),
            ("mutation:stryker", CheckOutcome.Blocked));
        checks.Should().OnlyContain(c =>
            c.Summary != null &&
            (c.Summary.Contains("failed", StringComparison.OrdinalIgnoreCase) ||
             c.Summary.Contains("stale", StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public async Task CompositeMutationCheckProvider_InStandardMode_ShouldForwardChangedLinesByFileToStryker()
    {
        using var repo = FakeStrykerRepo.Create(SampleOps);
        var storageDir = Path.Combine(repo.Root, "src", "Aion", "Internal", "Storage");
        Directory.CreateDirectory(storageDir);
        File.WriteAllText(
            Path.Combine(storageDir, "SlotWindow.cs"),
            string.Join("\n", Enumerable.Range(1, 200).Select(i => i switch
            {
                115 => "public bool Remove(int slot) { return true; }",
                160 => "public SlotWindow<T> Combine<TOp>(SlotWindow<T> other) => other;",
                180 => "public SlotWindow<T> Transform<TOp>() => this;",
                _ => $"// line {i}"
            })));

        var strykerInvokedForNonArithmetic = false;
        var nonArithmeticRunner = new FakeStrykerProcessRunner((_, args, _) =>
        {
            if (args.Contains("dotnet-stryker"))
                strykerInvokedForNonArithmetic = true;
            return (0, "ok", "");
        });

        var provider = new CompositeMutationCheckProvider(
            new MutatoCheckRunner(nonArithmeticRunner),
            new StrykerArithmeticCheckRunner(nonArithmeticRunner));

        var nonArithmeticChecks = await provider.RunAsync(new MutationCheckRequest(
            RepositoryRoot: repo.Root,
            ChangedProductionFiles: ["src/Aion/Internal/Storage/SlotWindow.cs"],
            ExplicitTargets: [],
            CoreChanged: true,
            GenericArithmeticChanged: true,
            TestOnlyChanges: false,
            ChangedLinesByFile: new Dictionary<string, IReadOnlyList<LineRange>>(StringComparer.OrdinalIgnoreCase)
            {
                ["src/Aion/Internal/Storage/SlotWindow.cs"] = [new LineRange(115, 118)]
            },
            IsFullMode: false,
            BuildPassed: true));

        strykerInvokedForNonArithmetic.Should().BeFalse();
        nonArithmeticChecks.Single(c => c.Name == "mutation:stryker").Outcome.Should().Be(CheckOutcome.NotRun);

        // Also verify single-operator line edit in NumericSpanOperations.cs scopes Stryker to only AddOperator<T>
        var scopedRunner = CreateStandardFakeRunner(BuildAllOperatorsJson(allKilled: true));
        var scopedProvider = new CompositeMutationCheckProvider(
            new MutatoCheckRunner(scopedRunner),
            new StrykerArithmeticCheckRunner(scopedRunner));

        var scopedChecks = await scopedProvider.RunAsync(new MutationCheckRequest(
            RepositoryRoot: repo.Root,
            ChangedProductionFiles: ["src/Aion/Internal/Operations/NumericSpanOperations.cs"],
            ExplicitTargets: [],
            CoreChanged: true,
            GenericArithmeticChanged: true,
            TestOnlyChanges: false,
            ChangedLinesByFile: new Dictionary<string, IReadOnlyList<LineRange>>(StringComparer.OrdinalIgnoreCase)
            {
                ["src/Aion/Internal/Operations/NumericSpanOperations.cs"] = [new LineRange(5, 6)]
            },
            IsFullMode: false,
            BuildPassed: true));

        var strykerCheck = scopedChecks.Single(c => c.Name == "mutation:stryker");
        strykerCheck.Outcome.Should().Be(CheckOutcome.Pass);
        strykerCheck.StrykerMutation!.SelectedSites.Should().ContainSingle(s => s.Symbol == "AddOperator<T>");
    }

    [Fact]
    public async Task RunAsync_WithCustomOutputDirectoryAndTimeout_ShouldRetainAllArtifactsThereAndIsolateWorkspace()
    {
        using var repo = FakeStrykerRepo.Create(SampleOps);
        var customOutputDir = Path.Combine(repo.Root, "artifacts", "custom-stryker-evidence");
        var runner = CreateStandardFakeRunner(BuildAllOperatorsJson(allKilled: true));
        var sut = new StrykerArithmeticCheckRunner(runner);

        var result = await sut.RunAsync(new StrykerArithmeticRequest(
            RepositoryRoot: repo.Root,
            CandidatePaths: ["src/Aion/TimeSeriesMath.cs"],
            IncludeAllOperators: false,
            SelectionReason: "Custom output dir check.",
            OutputDirectory: customOutputDir,
            Timeout: TimeSpan.FromSeconds(120)));

        result.Outcome.Should().Be(CheckOutcome.Pass);
        result.StrykerMutation.Should().NotBeNull();
        result.StrykerMutation!.Artifacts.JsonReportPath!.Should().StartWith(customOutputDir);
        result.StrykerMutation.Artifacts.HtmlReportPath!.Should().StartWith(customOutputDir);
        result.StrykerMutation.Artifacts.ConsoleLogPath!.Should().StartWith(customOutputDir);
        result.StrykerMutation.Artifacts.BaselineTrxPath!.Should().StartWith(customOutputDir);
        File.Exists(result.StrykerMutation.Artifacts.JsonReportPath).Should().BeTrue();
        File.Exists(result.StrykerMutation.Artifacts.HtmlReportPath).Should().BeTrue();
        File.Exists(result.StrykerMutation.Artifacts.ConsoleLogPath).Should().BeTrue();
        File.Exists(result.StrykerMutation.Artifacts.BaselineTrxPath).Should().BeTrue();
        Directory.Exists(Path.Combine(customOutputDir, "workspace")).Should().BeFalse();
    }

    private static FakeStrykerProcessRunner CreateStandardFakeRunner(
        string strykerJson,
        int strykerConsoleTestsFound = 3) =>
        new((fileName, args, workDir) =>
        {
            if (args.Contains("--help"))
                return (0, "Stryker mutator for .Net", "");

            if (args[0] == "test")
            {
                WriteBaselineTrx(args, workDir);
                return (0, "Passed!", "");
            }

            if (args.Contains("dotnet-stryker"))
            {
                WriteStrykerArtifacts(args, strykerJson);
                return (0,
                    $"[INF] Number of tests found: {strykerConsoleTestsFound} for project Aion.csproj.\n" +
                    "[INF] 89    mutants got status CompileError. Reason: Mutant caused compile errors\n",
                    "");
            }

            return (0, "", "");
        });

    private static void WriteBaselineTrx(IReadOnlyList<string> args, string workDir)
    {
        var resultsIdx = IndexOf(args, "--results-directory");
        var resultsDir = Path.IsPathRooted(args[resultsIdx + 1])
            ? args[resultsIdx + 1]
            : Path.Combine(workDir, args[resultsIdx + 1]);
        Directory.CreateDirectory(resultsDir);

        var xml = """
            <?xml version="1.0" encoding="utf-8"?>
            <TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
              <Results>
                <UnitTestResult testName="Aion.Test.TimeSeriesMathTest.AddFact" outcome="Passed" />
                <UnitTestResult testName="Aion.Test.TimeSeriesMathTest.AddTheory(offset: 0)" outcome="Passed" />
                <UnitTestResult testName="Aion.Test.TimeSeriesMathTest.AddTheory(offset: 64)" outcome="Passed" />
              </Results>
              <ResultSummary outcome="Completed">
                <Counters total="3" executed="3" passed="3" failed="0" error="0" timeout="0" aborted="0" notExecuted="0" />
              </ResultSummary>
            </TestRun>
            """;
        File.WriteAllText(Path.Combine(resultsDir, "baseline.trx"), xml);
    }

    private static void WriteStrykerArtifacts(IReadOnlyList<string> args, string json)
    {
        var outIdx = IndexOf(args, "--output");
        var reportsDir = Path.Combine(args[outIdx + 1], "reports");
        Directory.CreateDirectory(reportsDir);
        File.WriteAllText(Path.Combine(reportsDir, "mutation-report.json"), json);
        File.WriteAllText(Path.Combine(reportsDir, "mutation-report.html"), "<html></html>");
    }

    private static string BuildAllOperatorsJson(
        bool allKilled,
        bool surviveVectorAdd = false,
        bool inScopeCompileError = false)
    {
        var addVectorStatus = surviveVectorAdd ? "Survived" : (allKilled ? "Killed" : "NoCoverage");
        var addScalarStatus = inScopeCompileError ? "CompileError" : "Killed";
        return $$"""
            {
              "projectRoot": "C:\\ws\\src\\Aion",
              "schemaVersion": "1",
              "files": {
                "C:\\ws\\src\\Aion\\Internal\\Operations\\NumericSpanOperations.cs": {
                  "mutants": [
                    { "id": "1", "mutatorName": "Arithmetic mutation", "replacement": "left - right", "location": { "start": { "line": 5, "column": 40 }, "end": { "line": 5, "column": 52 } }, "status": "{{addScalarStatus}}" },
                    { "id": "2", "mutatorName": "Arithmetic mutation", "replacement": "left - right", "location": { "start": { "line": 6, "column": 64 }, "end": { "line": 6, "column": 76 } }, "status": "{{addVectorStatus}}" },
                    { "id": "3", "mutatorName": "Arithmetic mutation", "replacement": "left + right", "location": { "start": { "line": 11, "column": 40 }, "end": { "line": 11, "column": 52 } }, "status": "Killed" },
                    { "id": "4", "mutatorName": "Arithmetic mutation", "replacement": "left + right", "location": { "start": { "line": 12, "column": 64 }, "end": { "line": 12, "column": 76 } }, "status": "Killed" },
                    { "id": "5", "mutatorName": "Arithmetic mutation", "replacement": "left / right", "location": { "start": { "line": 17, "column": 40 }, "end": { "line": 17, "column": 52 } }, "status": "Killed" },
                    { "id": "6", "mutatorName": "Arithmetic mutation", "replacement": "left / right", "location": { "start": { "line": 18, "column": 64 }, "end": { "line": 18, "column": 76 } }, "status": "Killed" },
                    { "id": "7", "mutatorName": "Arithmetic mutation", "replacement": "left * right", "location": { "start": { "line": 23, "column": 40 }, "end": { "line": 23, "column": 52 } }, "status": "Killed" },
                    { "id": "8", "mutatorName": "Arithmetic mutation", "replacement": "left * right", "location": { "start": { "line": 24, "column": 64 }, "end": { "line": 24, "column": 76 } }, "status": "Killed" }
                  ]
                },
                "C:\\ws\\src\\Aion\\PeriodGeometry.cs": {
                  "mutants": [
                    { "id": "9", "mutatorName": "Equality", "replacement": "!=", "location": { "start": { "line": 10, "column": 1 }, "end": { "line": 10, "column": 3 } }, "status": "CompileError" },
                    { "id": "10", "mutatorName": "Equality", "replacement": "!=", "location": { "start": { "line": 12, "column": 1 }, "end": { "line": 12, "column": 3 } }, "status": "CompileError" }
                  ]
                }
              },
              "testFiles": {
                "C:\\ws\\tests\\Aion.Test\\TimeSeriesMathTest.cs": {
                  "tests": [
                    { "id": "t1", "name": "Aion.Test.TimeSeriesMathTest.AddFact" },
                    { "id": "t2", "name": "Aion.Test.TimeSeriesMathTest.AddTheory" },
                    { "id": "t3", "name": "Aion.Test.TimeSeriesMathTest.AddTheory" }
                  ]
                }
              }
            }
            """;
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

    private sealed class FakeStrykerRepo : IDisposable
    {
        public string Root { get; }

        private FakeStrykerRepo(string root) => Root = root;

        public static FakeStrykerRepo Create(string numericSpanOpsContent)
        {
            var root = Path.Combine(
                AppContext.BaseDirectory,
                "stryker-runner-tests",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(root, ".config"));
            Directory.CreateDirectory(Path.Combine(root, "src", "Aion", "Internal", "Operations"));
            Directory.CreateDirectory(Path.Combine(root, "src", "Aion.Assertions"));
            Directory.CreateDirectory(Path.Combine(root, "tests", "Aion.Test"));
            Directory.CreateDirectory(Path.Combine(root, "tests", "Shared"));
            Directory.CreateDirectory(Path.Combine(root, "verification", "vectors"));

            File.WriteAllText(Path.Combine(root, "Directory.Build.props"), "<Project />");
            File.WriteAllText(Path.Combine(root, "Directory.Packages.props"), "<Project />");
            File.WriteAllText(Path.Combine(root, "global.json"), "{}");
            File.WriteAllText(Path.Combine(root, "README.md"), "# Aion");
            File.WriteAllText(Path.Combine(root, ".config", "dotnet-tools.json"), """
                {
                  "version": 1,
                  "isRoot": true,
                  "tools": {
                    "dotnet-stryker": {
                      "version": "5.2.0",
                      "commands": ["dotnet-stryker"],
                      "rollForward": false
                    }
                  }
                }
                """);
            File.WriteAllText(Path.Combine(root, "src", "Aion", "Aion.csproj"), "<Project />");
            File.WriteAllText(Path.Combine(root, "src", "Aion", "Internal", "Operations", "NumericSpanOperations.cs"), numericSpanOpsContent);
            File.WriteAllText(Path.Combine(root, "src", "Aion.Assertions", "Aion.Assertions.csproj"), "<Project />");
            File.WriteAllText(Path.Combine(root, "tests", "Aion.Test", "Aion.Test.csproj"), "<Project />");

            return new FakeStrykerRepo(root);
        }

        public void Dispose()
        {
            if (Directory.Exists(Root))
                Directory.Delete(Root, recursive: true);
        }
    }

    private sealed class FakeStrykerProcessRunner : IProcessRunner
    {
        private readonly Func<string, IReadOnlyList<string>, string, CancellationToken, Task<(int ExitCode, string StdOut, string StdErr)>> _handler;

        public List<(string FileName, IReadOnlyList<string> Arguments, string WorkingDirectory)> Calls { get; } = [];

        public FakeStrykerProcessRunner()
            : this((_, _, _, _) => Task.FromResult((0, "", "")))
        {
        }

        public FakeStrykerProcessRunner(Func<string, IReadOnlyList<string>, string, (int ExitCode, string StdOut, string StdErr)> syncHandler)
            : this((f, a, w, _) => Task.FromResult(syncHandler(f, a, w)))
        {
        }

        public FakeStrykerProcessRunner(Func<string, IReadOnlyList<string>, string, CancellationToken, Task<(int ExitCode, string StdOut, string StdErr)>> asyncHandler)
        {
            _handler = asyncHandler;
        }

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
}
