using Aion.Verify.Execution;
using Aion.Verify.Models;
using Aion.Verify.Modes;
using Aion.Verify.Mutation;
using FluentAssertions;
using Xunit;

namespace Aion.Verify.Test;

public sealed class WeeklyVerificationRunnerTest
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
    public async Task RunAsync_StorageArithmeticSlot_ShouldRunBaselineExpandedFsCheckMutatoAndStrykerAndPreserveReplayData()
    {
        using var repo = FakeWeeklyRepo.Create(SampleNumericSpanOps);
        var outputDir = Path.Combine(repo.Root, "artifacts", "weekly-arith");
        var processRunner = CreateWeeklyProcessRunner(mutatoSurvived: 0);
        var sut = CreateRunner(processRunner);

        var report = await sut.RunAsync(new WeeklyVerificationRequest(
            RepositoryRoot: repo.Root,
            RotationSlot: "storage-arithmetic",
            FsCheckSamples: 500,
            FsCheckSeed: "1900857333478832510,12232759081967445215",
            KnownFailures: [],
            OutputDirectory: outputDir,
            Timeout: TimeSpan.FromSeconds(180),
            UtcNowOverride: new DateTimeOffset(2026, 1, 11, 4, 0, 0, TimeSpan.Zero)));

        report.OverallOutcome.Should().Be(CheckOutcome.Pass);
        report.ExitCode.Should().Be(0);
        report.Selection.Mode.Should().Be("weekly");
        report.Selection.RotationSlot.Should().Be("storage-arithmetic");
        report.Selection.RotationWeek.Should().Be("2026-W02");
        report.Checks.Select(c => c.Name).Should().Equal(
            "baseline:build",
            "baseline:Aion.Test",
            "properties:fscheck",
            "mutation:mutato",
            "mutation:stryker");

        var fscheck = report.Checks.Single(c => c.Name == "properties:fscheck");
        fscheck.Outcome.Should().Be(CheckOutcome.Pass);
        fscheck.PropertyCheck.Should().NotBeNull();
        fscheck.PropertyCheck!.SampleCount.Should().Be(500);
        fscheck.PropertyCheck.RunSeed.Should().Be("1900857333478832510,12232759081967445215");
        fscheck.PropertyCheck.MinimizedCounterexample.Should().BeNull();
        fscheck.PropertyCheck.ReplayCommands.Should().Contain(cmd =>
            cmd.Contains("AION_FSCHECK_MAX_TEST=500", StringComparison.Ordinal) &&
            cmd.Contains("1900857333478832510,12232759081967445215", StringComparison.Ordinal));

        var fscheckCall = processRunner.Calls.Single(c =>
            c.FileName == "dotnet" &&
            c.Arguments.Contains("test") &&
            c.Arguments.Any(a => a.Contains("StorageHistoryPropertyTest", StringComparison.Ordinal)));
        fscheckCall.Arguments.Should().Contain("AION_FSCHECK_MAX_TEST=500");
        fscheckCall.Arguments.Should().Contain("AION_FSCHECK_REPLAY=1900857333478832510,12232759081967445215");

        report.Checks.Single(c => c.Name == "mutation:mutato").Outcome.Should().Be(CheckOutcome.Pass);
        report.Checks.Single(c => c.Name == "mutation:stryker").Outcome.Should().Be(CheckOutcome.Pass);

        File.Exists(Path.Combine(outputDir, "baseline", "build.log")).Should().BeTrue();
        File.Exists(Path.Combine(outputDir, "baseline", "aion-test-baseline.trx")).Should().BeTrue();
        File.Exists(Path.Combine(outputDir, "fscheck", "fscheck-property.trx")).Should().BeTrue();
        File.Exists(Path.Combine(outputDir, "fscheck", "fscheck-property.log")).Should().BeTrue();
        File.Exists(Path.Combine(outputDir, "mutato", "mutato-report.json")).Should().BeTrue();
        File.Exists(Path.Combine(outputDir, "stryker", "output", "reports", "mutation-report.json")).Should().BeTrue();
    }

    [Fact]
    public async Task RunAsync_AutoIsoWeekNonArithmeticSlot_ShouldRunMutatoAndMarkStrykerNotRunAndGenerateSeed()
    {
        using var repo = FakeWeeklyRepo.Create(SampleNumericSpanOps);
        var outputDir = Path.Combine(repo.Root, "artifacts", "weekly-agg");
        var processRunner = CreateWeeklyProcessRunner(mutatoSurvived: 1);
        var sut = CreateRunner(processRunner);

        // 2026-01-18 is ISO week 3 -> index 2 -> aggregation-geometry
        var report = await sut.RunAsync(new WeeklyVerificationRequest(
            RepositoryRoot: repo.Root,
            RotationSlot: null,
            FsCheckSamples: 500,
            FsCheckSeed: null,
            KnownFailures: [],
            OutputDirectory: outputDir,
            Timeout: TimeSpan.FromSeconds(180),
            UtcNowOverride: new DateTimeOffset(2026, 1, 18, 4, 0, 0, TimeSpan.Zero)));

        report.Selection.RotationSlot.Should().Be("aggregation-geometry");
        report.Selection.RotationWeek.Should().Be("2026-W03");
        report.OverallOutcome.Should().Be(CheckOutcome.Review);
        report.ExitCode.Should().Be(0);

        var fscheck = report.Checks.Single(c => c.Name == "properties:fscheck");
        fscheck.Outcome.Should().Be(CheckOutcome.Pass);
        fscheck.PropertyCheck.Should().NotBeNull();
        FsCheckHelper.TryNormalizeSeed(fscheck.PropertyCheck!.RunSeed, out _, out _).Should().BeTrue();

        report.Checks.Single(c => c.Name == "mutation:mutato").Outcome.Should().Be(CheckOutcome.Review);
        report.Checks.Single(c => c.Name == "mutation:stryker").Outcome.Should().Be(CheckOutcome.NotRun);
    }

    [Fact]
    public async Task RunAsync_WithInvalidRotationSlot_ShouldReturnIncompleteWithoutRunningProcesses()
    {
        using var repo = FakeWeeklyRepo.Create(SampleNumericSpanOps);
        var processRunner = new FakeProcessRunner((_, _, _) => (0, "", ""));
        var sut = CreateRunner(processRunner);

        var report = await sut.RunAsync(new WeeklyVerificationRequest(
            RepositoryRoot: repo.Root,
            RotationSlot: "not-a-slot",
            FsCheckSamples: 500,
            FsCheckSeed: null,
            KnownFailures: [],
            OutputDirectory: Path.Combine(repo.Root, "artifacts", "weekly-invalid"),
            UtcNowOverride: new DateTimeOffset(2026, 1, 11, 4, 0, 0, TimeSpan.Zero)));

        report.OverallOutcome.Should().Be(CheckOutcome.Incomplete);
        report.ExitCode.Should().Be(1);
        report.Checks.Should().ContainSingle(c => c.Name == "selection" && c.Outcome == CheckOutcome.Incomplete);
        processRunner.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task RunAsync_WhenExpandedFsCheckFalsifies_ShouldReportRealFailWithMinimizedCounterexampleAndReplaySeed()
    {
        using var repo = FakeWeeklyRepo.Create(SampleNumericSpanOps);
        var outputDir = Path.Combine(repo.Root, "artifacts", "weekly-fscheck-fail");
        var processRunner = CreateWeeklyProcessRunner(mutatoSurvived: 0, fsCheckMode: FsCheckSimulationMode.Falsified);
        var sut = CreateRunner(processRunner);

        var report = await sut.RunAsync(new WeeklyVerificationRequest(
            RepositoryRoot: repo.Root,
            RotationSlot: "storage-window",
            FsCheckSamples: 500,
            FsCheckSeed: "1900857333478832510,12232759081967445215",
            KnownFailures: [],
            OutputDirectory: outputDir,
            Timeout: TimeSpan.FromSeconds(180),
            UtcNowOverride: new DateTimeOffset(2026, 1, 4, 4, 0, 0, TimeSpan.Zero)));

        report.OverallOutcome.Should().Be(CheckOutcome.Fail);
        report.ExitCode.Should().Be(1);

        var fscheck = report.Checks.Single(c => c.Name == "properties:fscheck");
        fscheck.Outcome.Should().Be(CheckOutcome.Fail);
        fscheck.PropertyCheck.Should().NotBeNull();
        fscheck.PropertyCheck!.SampleCount.Should().Be(500);
        fscheck.PropertyCheck.RunSeed.Should().Be("1900857333478832510,12232759081967445215");
        fscheck.PropertyCheck.FailingStepSeed.Should().Be("3929899450073130541,16376607413541137627,3");
        fscheck.PropertyCheck.TestsBeforeFailure.Should().Be(2);
        fscheck.PropertyCheck.Shrinks.Should().Be(5);
        fscheck.PropertyCheck.MinimizedCounterexample.Should().Be("Left=[]; Right=[remove(0)]");
        fscheck.PropertyCheck.ReplayCommands.Should().Contain(c => c.Contains("3929899450073130541,16376607413541137627,3", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RunAsync_WhenExpandedFsCheckTimesOut_ShouldReportIncompleteNotFail()
    {
        using var repo = FakeWeeklyRepo.Create(SampleNumericSpanOps);
        var outputDir = Path.Combine(repo.Root, "artifacts", "weekly-fscheck-timeout");
        var processRunner = CreateWeeklyProcessRunner(mutatoSurvived: 0, fsCheckMode: FsCheckSimulationMode.Timeout);
        var sut = CreateRunner(processRunner);

        var report = await sut.RunAsync(new WeeklyVerificationRequest(
            RepositoryRoot: repo.Root,
            RotationSlot: "storage-window",
            FsCheckSamples: 500,
            FsCheckSeed: "42,99",
            KnownFailures: [],
            OutputDirectory: outputDir,
            Timeout: TimeSpan.FromMilliseconds(50),
            UtcNowOverride: new DateTimeOffset(2026, 1, 4, 4, 0, 0, TimeSpan.Zero)));

        report.OverallOutcome.Should().Be(CheckOutcome.Incomplete);
        report.ExitCode.Should().Be(1);

        var fscheck = report.Checks.Single(c => c.Name == "properties:fscheck");
        fscheck.Outcome.Should().Be(CheckOutcome.Incomplete);
        fscheck.PropertyCheck.Should().NotBeNull();
        fscheck.PropertyCheck!.RunSeed.Should().Be("42,99");
        fscheck.PropertyCheck.SampleCount.Should().Be(500);
    }

    [Fact]
    public async Task RunAsync_WhenMutationToolTimesOut_ShouldReportIncompleteDistinctFromRegressionWhilePreservingPassingFsCheck()
    {
        using var repo = FakeWeeklyRepo.Create(SampleNumericSpanOps);
        var outputDir = Path.Combine(repo.Root, "artifacts", "weekly-mutato-timeout");
        var processRunner = CreateWeeklyProcessRunner(mutatoSurvived: 0, mutatoTimeout: true);
        var sut = CreateRunner(processRunner);

        var report = await sut.RunAsync(new WeeklyVerificationRequest(
            RepositoryRoot: repo.Root,
            RotationSlot: "storage-window",
            FsCheckSamples: 500,
            FsCheckSeed: "42,99",
            KnownFailures: [],
            OutputDirectory: outputDir,
            Timeout: TimeSpan.FromMilliseconds(150),
            UtcNowOverride: new DateTimeOffset(2026, 1, 4, 4, 0, 0, TimeSpan.Zero)));

        report.OverallOutcome.Should().Be(CheckOutcome.Incomplete);
        report.ExitCode.Should().Be(1);
        report.Checks.Single(c => c.Name == "properties:fscheck").Outcome.Should().Be(CheckOutcome.Pass);
        report.Checks.Single(c => c.Name == "mutation:mutato").Outcome.Should().Be(CheckOutcome.Incomplete);
    }

    private enum FsCheckSimulationMode
    {
        Pass,
        Falsified,
        Timeout
    }

    private static WeeklyVerificationRunner CreateRunner(IProcessRunner processRunner)
    {
        var envProbe = new FakeEnvironmentProbe();
        var mutato = new MutatoCheckRunner(processRunner);
        var stryker = new StrykerArithmeticCheckRunner(processRunner);
        return new WeeklyVerificationRunner(processRunner, envProbe, mutato, stryker);
    }

    private static FakeProcessRunner CreateWeeklyProcessRunner(
        int mutatoSurvived,
        FsCheckSimulationMode fsCheckMode = FsCheckSimulationMode.Pass,
        bool mutatoTimeout = false)
    {
        return new FakeProcessRunner(async (fileName, args, wd, ct) =>
        {
            if (fileName == "dotnet" && args.Count > 0 && args[0] == "build")
                return (0, "Build succeeded.", "");

            if (fileName == "dotnet" && args.Contains("mutato") && args.Contains("--version"))
                return (0, "0.9.15", "");

            if (fileName == "dotnet" && args.Contains("dotnet-stryker") && args.Contains("--help"))
                return (0, "Stryker.NET 5.2.0", "");

            // Expanded FsCheck property run
            if (fileName == "dotnet" && args.Count > 0 && args[0] == "test" &&
                args.Any(a => a.Contains("StorageHistoryPropertyTest", StringComparison.Ordinal)))
            {
                if (fsCheckMode == FsCheckSimulationMode.Timeout)
                {
                    await Task.Delay(TimeSpan.FromSeconds(10), ct);
                }

                var resultsDir = GetArgValue(args, "--results-directory")!;
                var loggerArg = GetArgValue(args, "--logger") ?? "trx;LogFileName=fscheck-property.trx";
                var trxName = loggerArg.Split("LogFileName=", StringSplitOptions.None).Last();
                Directory.CreateDirectory(resultsDir);

                if (fsCheckMode == FsCheckSimulationMode.Falsified)
                {
                    File.WriteAllText(Path.Combine(resultsDir, trxName), CreateFsCheckFailedTrx());
                    return (1, "Failed! - Failed: 1, Passed: 21, Total: 22", "");
                }

                File.WriteAllText(Path.Combine(resultsDir, trxName), CreatePassingTrx("Aion.Test.StorageHistoryPropertyTest.GeneratedStorageHistories_ShouldMatchIndependentExpectationsAcrossAllProfilePairs"));
                return (0, "Passed! - Failed: 0, Passed: 1, Total: 1", "");
            }

            // Baseline or Stryker TRX run
            if (fileName == "dotnet" && args.Count > 0 && args[0] == "test")
            {
                var resultsDir = GetArgValue(args, "--results-directory")!;
                var loggerArg = GetArgValue(args, "--logger") ?? "trx;LogFileName=baseline.trx";
                var trxName = loggerArg.Contains("LogFileName=", StringComparison.OrdinalIgnoreCase)
                    ? loggerArg.Split("LogFileName=", StringSplitOptions.None).Last().Trim('"')
                    : "baseline.trx";
                Directory.CreateDirectory(resultsDir);
                File.WriteAllText(Path.Combine(resultsDir, trxName), CreatePassingTrx("Aion.Test.TimeSeriesMathTest.Add_Works"));
                return (0, "Passed! - Failed: 0, Passed: 1, Total: 1", "");
            }

            // Mutato run
            if (fileName == "dotnet" && args.Contains("mutato"))
            {
                if (mutatoTimeout)
                {
                    await Task.Delay(TimeSpan.FromSeconds(10), ct);
                }

                var jsonPath = GetArgValue(args, "--json")!;
                var htmlPath = GetArgValue(args, "--html")!;
                Directory.CreateDirectory(Path.GetDirectoryName(jsonPath)!);
                File.WriteAllText(jsonPath, CreateMutatoJson(mutatoSurvived));
                File.WriteAllText(htmlPath, "<html><body>mutato</body></html>");
                return (0, "Mutato completed.", "");
            }

            // Stryker run
            if (fileName == "dotnet" && args.Contains("dotnet-stryker"))
            {
                var outputDir = GetArgValue(args, "--output")!;
                var reportsDir = Path.Combine(outputDir, "reports");
                Directory.CreateDirectory(reportsDir);
                File.WriteAllText(Path.Combine(reportsDir, "mutation-report.json"), CreateStrykerJson());
                File.WriteAllText(Path.Combine(reportsDir, "mutation-report.html"), "<html><body>stryker</body></html>");
                return (0, "[INF] Number of tests found: 1 for project Aion.csproj.\n", "");
            }

            return (0, "", "");
        });
    }

    private static string? GetArgValue(IReadOnlyList<string> args, string flag)
    {
        for (var i = 0; i < args.Count - 1; i++)
        {
            if (args[i] == flag)
                return args[i + 1];
        }
        return null;
    }

    private static string CreatePassingTrx(string testName) => $"""
        <?xml version="1.0" encoding="utf-8"?>
        <TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
          <Results>
            <UnitTestResult testName="{testName}" outcome="Passed" />
          </Results>
          <ResultSummary outcome="Completed">
            <Counters total="1" executed="1" passed="1" failed="0" error="0" timeout="0" aborted="0" notExecuted="0" />
          </ResultSummary>
        </TestRun>
        """;

    private static string CreateFsCheckFailedTrx() => """
        <?xml version="1.0" encoding="utf-8"?>
        <TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
          <Results>
            <UnitTestResult testName="Aion.Test.StorageHistoryPropertyTest.GeneratedStorageHistories_ShouldMatchIndependentExpectationsAcrossAllProfilePairs" outcome="Failed">
              <Output>
                <ErrorInfo>
                  <Message>FsCheck.PropertyFailedException :
        Falsifiable, after 2 tests (5 shrinks) (1900857333478832510,12232759081967445215)
        Last step was invoked with size of 3 and seed of (3929899450073130541,16376607413541137627):
        Original:
        Left=[set(0)=10]; Right=[remove(64)]
        Shrunk:
        Left=[]; Right=[remove(0)]
        with exception:
        System.IndexOutOfRangeException: Index was outside the bounds of the array.</Message>
                </ErrorInfo>
              </Output>
            </UnitTestResult>
          </Results>
          <ResultSummary outcome="Failed">
            <Counters total="22" executed="22" passed="21" failed="1" error="0" timeout="0" aborted="0" notExecuted="0" />
          </ResultSummary>
        </TestRun>
        """;

    private static string CreateMutatoJson(int survived)
    {
        var status = survived > 0 ? "Survived" : "Killed";
        return $$"""
            {
              "schemaVersion": "1",
              "files": {
                "src/Aion/PeriodGeometry.cs": {
                  "language": "cs",
                  "source": "public static class PeriodGeometry {}",
                  "mutants": [
                    {
                      "id": "1",
                      "mutatorName": "Equality",
                      "replacement": ">",
                      "location": { "start": { "line": 10, "column": 1 }, "end": { "line": 10, "column": 3 } },
                      "status": "{{status}}"
                    }
                  ]
                }
              },
              "testFiles": {
                "tests/Aion.Test/TimeSeriesMathTest.cs": {
                  "tests": [
                    { "id": "t1", "name": "Aion.Test.TimeSeriesMathTest.Add_Works" }
                  ]
                }
              }
            }
            """;
    }

    private static string CreateStrykerJson() => """
        {
          "schemaVersion": "1",
          "files": {
            "Internal/Operations/NumericSpanOperations.cs": {
              "language": "cs",
              "source": "",
              "mutants": [
                { "id": "1", "mutatorName": "Arithmetic", "replacement": "-", "location": { "start": { "line": 6, "column": 1 }, "end": { "line": 6, "column": 2 } }, "status": "Killed" },
                { "id": "2", "mutatorName": "Arithmetic", "replacement": "-", "location": { "start": { "line": 7, "column": 1 }, "end": { "line": 7, "column": 2 } }, "status": "Killed" },
                { "id": "3", "mutatorName": "Arithmetic", "replacement": "+", "location": { "start": { "line": 11, "column": 1 }, "end": { "line": 11, "column": 2 } }, "status": "Killed" },
                { "id": "4", "mutatorName": "Arithmetic", "replacement": "+", "location": { "start": { "line": 12, "column": 1 }, "end": { "line": 12, "column": 2 } }, "status": "Killed" },
                { "id": "5", "mutatorName": "Arithmetic", "replacement": "/", "location": { "start": { "line": 16, "column": 1 }, "end": { "line": 16, "column": 2 } }, "status": "Killed" },
                { "id": "6", "mutatorName": "Arithmetic", "replacement": "/", "location": { "start": { "line": 17, "column": 1 }, "end": { "line": 17, "column": 2 } }, "status": "Killed" },
                { "id": "7", "mutatorName": "Arithmetic", "replacement": "*", "location": { "start": { "line": 21, "column": 1 }, "end": { "line": 21, "column": 2 } }, "status": "Killed" },
                { "id": "8", "mutatorName": "Arithmetic", "replacement": "*", "location": { "start": { "line": 22, "column": 1 }, "end": { "line": 22, "column": 2 } }, "status": "Killed" }
              ]
            }
          },
          "testFiles": {
            "tests/Aion.Test/TimeSeriesMathTest.cs": {
              "tests": [
                { "id": "t1", "name": "Aion.Test.TimeSeriesMathTest.Add_Works" }
              ]
            }
          }
        }
        """;

    private sealed class FakeEnvironmentProbe : IEnvironmentProbe
    {
        public Task<EnvironmentMetadata> ProbeAsync(string repositoryRoot, CancellationToken cancellationToken = default) =>
            Task.FromResult(new EnvironmentMetadata(
                Revision: "abc1234",
                Branch: "main",
                WorkingChanges: new WorkingTreeStatus(true, true, []),
                SdkVersion: "10.0.405",
                OsDescription: "TestOS",
                StartedAtUtc: new DateTimeOffset(2026, 1, 11, 4, 0, 0, TimeSpan.Zero)));
    }

    private sealed class FakeProcessRunner : IProcessRunner
    {
        private readonly Func<string, IReadOnlyList<string>, string, CancellationToken, Task<(int ExitCode, string StdOut, string StdErr)>> _handler;
        public List<(string FileName, IReadOnlyList<string> Arguments, string WorkingDirectory)> Calls { get; } = [];

        public FakeProcessRunner(Func<string, IReadOnlyList<string>, string, (int, string, string)> handler)
            : this((f, a, w, _) => Task.FromResult(handler(f, a, w)))
        {
        }

        public FakeProcessRunner(Func<string, IReadOnlyList<string>, string, CancellationToken, Task<(int, string, string)>> handler)
        {
            _handler = handler;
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

    private sealed class FakeWeeklyRepo : IDisposable
    {
        public string Root { get; }

        private FakeWeeklyRepo(string root) => Root = root;

        public static FakeWeeklyRepo Create(string numericSpanOps)
        {
            var root = Path.Combine(AppContext.BaseDirectory, "test-tmp", $"aion-verify-weekly-{Guid.NewGuid():N}");
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, "Aion.slnx"), "<Solution />");
            File.WriteAllText(Path.Combine(root, "Directory.Build.props"), "<Project />");
            File.WriteAllText(Path.Combine(root, "Directory.Packages.props"), "<Project />");
            File.WriteAllText(Path.Combine(root, "global.json"), "{}");
            Directory.CreateDirectory(Path.Combine(root, ".config"));
            File.WriteAllText(Path.Combine(root, ".config", "dotnet-tools.json"), """
                {
                  "version": 1,
                  "isRoot": true,
                  "tools": {
                    "mutato": { "version": "0.9.15", "commands": ["mutato"] },
                    "dotnet-stryker": { "version": "5.2.0", "commands": ["dotnet-stryker"] }
                  }
                }
                """);
            Directory.CreateDirectory(Path.Combine(root, "src", "Aion", "Internal", "Storage"));
            Directory.CreateDirectory(Path.Combine(root, "src", "Aion", "Internal", "Operations"));
            Directory.CreateDirectory(Path.Combine(root, "src", "Aion", "Internal", "Generation"));
            Directory.CreateDirectory(Path.Combine(root, "src", "Aion.Assertions"));
            Directory.CreateDirectory(Path.Combine(root, "tests", "Aion.Test"));
            Directory.CreateDirectory(Path.Combine(root, "tests", "Shared"));
            Directory.CreateDirectory(Path.Combine(root, "verification", "vectors"));

            File.WriteAllText(Path.Combine(root, "src", "Aion", "Aion.csproj"), "<Project />");
            File.WriteAllText(Path.Combine(root, "tests", "Aion.Test", "Aion.Test.csproj"), "<Project />");
            File.WriteAllText(Path.Combine(root, "src", "Aion", "Internal", "Operations", "NumericSpanOperations.cs"), numericSpanOps);
            File.WriteAllText(Path.Combine(root, "src", "Aion", "Internal", "Operations", "SortedArrayMath.cs"), "internal static class SortedArrayMath {}");
            File.WriteAllText(Path.Combine(root, "src", "Aion", "Internal", "Storage", "SlotWindow.cs"), "internal sealed class SlotWindow<T> {}");
            File.WriteAllText(Path.Combine(root, "src", "Aion", "Internal", "Storage", "AdaptiveWindow.cs"), "internal sealed class AdaptiveWindow<T> {}");
            File.WriteAllText(Path.Combine(root, "src", "Aion", "Internal", "Storage", "AdaptiveWindow.Operations.cs"), "internal sealed partial class AdaptiveWindow<T> {}");
            File.WriteAllText(Path.Combine(root, "src", "Aion", "Internal", "Storage", "AdaptiveBlock.cs"), "internal sealed class AdaptiveBlock<T> {}");
            File.WriteAllText(Path.Combine(root, "src", "Aion", "TimeSeriesMath.cs"), "public static class TimeSeriesMath {}");
            File.WriteAllText(Path.Combine(root, "src", "Aion", "TimeSeries.cs"), "public sealed class TimeSeries<T> {}");
            File.WriteAllText(Path.Combine(root, "src", "Aion", "PeriodGeometry.cs"), "public static class PeriodGeometry {}");
            File.WriteAllText(Path.Combine(root, "src", "Aion", "AggregationPlan.cs"), "public sealed class AggregationPlan {}");
            File.WriteAllText(Path.Combine(root, "src", "Aion", "Aggregators.cs"), "public static class Aggregators {}");
            File.WriteAllText(Path.Combine(root, "src", "Aion", "TimeSeriesAggregation.cs"), "public static class TimeSeriesAggregation {}");
            File.WriteAllText(Path.Combine(root, "src", "Aion", "Internal", "Generation", "GenerationComposition.cs"), "internal static class GenerationComposition {}");
            File.WriteAllText(Path.Combine(root, "src", "Aion", "Internal", "Generation", "GenerationGrid.cs"), "internal static class GenerationGrid {}");
            File.WriteAllText(Path.Combine(root, "src", "Aion", "Internal", "Generation", "GeneratorStrategies.cs"), "internal static class GeneratorStrategies {}");

            return new FakeWeeklyRepo(root);
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Root))
                    Directory.Delete(Root, recursive: true);
            }
            catch
            {
            }
        }
    }
}
