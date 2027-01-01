using Aion.Verify.Execution;
using Aion.Verify.Models;
using Aion.Verify.Modes;
using Aion.Verify.Mutation;
using FluentAssertions;
using Xunit;

namespace Aion.Verify.Test;

public class MutatoCheckRunnerTest
{
    [Fact]
    public async Task RunAsync_WhenCoreScopeIsEmpty_ShouldReturnNotRunWithoutInvokingMutato()
    {
        using var repo = new TempMutatoRepo();
        var processRunner = new ScriptedProcessRunner((_, _, _) =>
            throw new InvalidOperationException("Mutato should not be invoked for empty Core scope."));

        var sut = new MutatoCheckRunner(processRunner);
        var check = await sut.RunMutatoAsync(new MutationCheckRequest(
            RepositoryRoot: repo.Root,
            ChangedProductionFiles: ["src/Aion.Formulas/FormulaEngine.cs"],
            ExplicitTargets: [],
            CoreChanged: false,
            GenericArithmeticChanged: false,
            TestOnlyChanges: false));

        check.Name.Should().Be("mutation:mutato");
        check.Outcome.Should().Be(CheckOutcome.NotRun);
        processRunner.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task RunAsync_WhenMutatoToolIsNotRestored_ShouldReturnBlocked()
    {
        using var repo = new TempMutatoRepo();
        var processRunner = new ScriptedProcessRunner((_, args, _) =>
        {
            if (args.Contains("--version"))
                return (1, "", "Cannot find a tool in the manifest file that has a command named 'mutato'. Run \"dotnet tool restore\".");
            return (0, "", "");
        });

        var sut = new MutatoCheckRunner(processRunner);
        var check = await sut.RunMutatoAsync(new MutationCheckRequest(
            RepositoryRoot: repo.Root,
            ChangedProductionFiles: ["src/Aion/Internal/Storage/SlotWindow.cs"],
            ExplicitTargets: [],
            CoreChanged: true,
            GenericArithmeticChanged: true,
            TestOnlyChanges: false,
            CleanCoreTestBaseline: CreateCleanBaseline("Aion.Test.TimeSeriesTest.Alpha", "Aion.Test.TimeSeriesTest.Beta")));

        check.Outcome.Should().Be(CheckOutcome.Blocked);
        check.Summary.Should().Contain("dotnet tool restore");
    }

    [Fact]
    public async Task RunAsync_WhenAllMutantsKilledAndDiscoveryMatches_ShouldPassIsolateStagingAndRetainArtifacts()
    {
        using var repo = new TempMutatoRepo();
        var outputDir = Path.Combine(repo.Root, "artifacts", "custom-mutato-out");
        string? observedWorkingDir = null;
        IReadOnlyList<string>? observedMutatoArgs = null;

        var processRunner = new ScriptedProcessRunner((_, args, workingDir) =>
        {
            if (args.Contains("--version"))
                return (0, "0.9.15+test", "");

            observedWorkingDir = workingDir;
            observedMutatoArgs = args;

            // Simulate Mutato writing instrumented outputs inside its working directory
            var stageBin = Path.Combine(workingDir, "src", "Aion", "bin", "mutato-release");
            Directory.CreateDirectory(stageBin);
            File.WriteAllText(Path.Combine(stageBin, "Aion.dll"), "instrumented");

            var jsonPath = GetOptionValue(args, "--json")!;
            var htmlPath = GetOptionValue(args, "--html")!;
            File.WriteAllText(htmlPath, "<html><body>ok</body></html>");
            File.WriteAllText(jsonPath, CreateMutatoJson(
                filePath: Path.Combine(workingDir, "src", "Aion", "Internal", "Storage", "SlotWindow.cs"),
                mutants:
                [
                    ("1", "Comparison", ">= -> >", "Killed", null, 118),
                    ("2", "Arithmetic", "- -> +", "Killed", null, 117)
                ],
                testNames: ["Aion.Test.TimeSeriesTest.Alpha", "Aion.Test.TimeSeriesTest.Beta"]));

            return (0, "Baseline: 2 passed", "");
        });

        var sut = new MutatoCheckRunner(processRunner);
        var check = await sut.RunMutatoAsync(new MutationCheckRequest(
            RepositoryRoot: repo.Root,
            ChangedProductionFiles: [],
            ExplicitTargets: ["src/Aion/Internal/Storage/SlotWindow.cs:115-129"],
            CoreChanged: true,
            GenericArithmeticChanged: true,
            TestOnlyChanges: true,
            CleanCoreTestBaseline: CreateCleanBaseline("Aion.Test.TimeSeriesTest.Alpha", "Aion.Test.TimeSeriesTest.Beta"),
            OutputDirectory: outputDir));

        check.Outcome.Should().Be(CheckOutcome.Pass);
        check.Mutation.Should().NotBeNull();
        check.Mutation!.Killed.Should().Be(2);
        check.Mutation.Survived.Should().Be(0);
        check.Mutation.Discovery.Should().NotBeNull();
        check.Mutation.Discovery!.Matched.Should().BeTrue();
        check.Mutation.Discovery.CleanDiscovered.Should().Be(2);
        check.Mutation.Discovery.ExpectedMutatoDiscovered.Should().Be(2);
        check.Mutation.Discovery.MutatoDiscovered.Should().Be(2);

        // Explicit production + test projects, Release, <= 2 workers
        observedMutatoArgs.Should().NotBeNull();
        GetOptionValue(observedMutatoArgs!, "--project").Should().Be("src/Aion/Aion.csproj");
        GetOptionValue(observedMutatoArgs!, "--test-project").Should().Be("tests/Aion.Test/Aion.Test.csproj");
        GetOptionValue(observedMutatoArgs!, "-c").Should().Be("Release");
        int.Parse(GetOptionValue(observedMutatoArgs!, "--workers")!).Should().BeLessThanOrEqualTo(2);
        GetOptionValue(observedMutatoArgs!, "--files").Should().Be("src/Aion/Internal/Storage/SlotWindow.cs:115-129");

        // Isolation: staging dir was distinct from repoRoot, deleted after run, and repoRoot src/Aion/bin stayed clean
        observedWorkingDir.Should().NotBeNull();
        Path.GetFullPath(observedWorkingDir!).Should().NotBe(Path.GetFullPath(repo.Root));
        Directory.Exists(observedWorkingDir).Should().BeFalse("disposable staging directory must be cleaned up");
        Directory.Exists(Path.Combine(repo.Root, "src", "Aion", "bin")).Should().BeFalse("repo build outputs must never be contaminated");

        // Retained artifacts exist and are listed
        File.Exists(Path.Combine(outputDir, "mutato-stdout.log")).Should().BeTrue();
        File.Exists(Path.Combine(outputDir, "mutato-stderr.log")).Should().BeTrue();
        File.Exists(Path.Combine(outputDir, "mutato-report.json")).Should().BeTrue();
        File.Exists(Path.Combine(outputDir, "mutato-report.html")).Should().BeTrue();
        check.Mutation.ArtifactPaths.Should().HaveCount(4);
    }

    [Fact]
    public async Task RunAsync_WhenMutantSurvivesOrIsUncovered_ShouldReturnReviewAndReportAllBucketsSeparately()
    {
        using var repo = new TempMutatoRepo();
        var processRunner = new ScriptedProcessRunner((_, args, workingDir) =>
        {
            if (args.Contains("--version"))
                return (0, "0.9.15+test", "");

            var jsonPath = GetOptionValue(args, "--json")!;
            var htmlPath = GetOptionValue(args, "--html")!;
            File.WriteAllText(htmlPath, "<html/>");
            File.WriteAllText(jsonPath, CreateMutatoJson(
                filePath: Path.Combine(workingDir, "src", "Aion", "Internal", "Storage", "SlotWindow.cs"),
                mutants:
                [
                    ("1", "Comparison", ">= -> >", "Survived", null, 118),
                    ("2", "Boolean", "false -> true", "NoCoverage", null, 119),
                    ("3", "Arithmetic", "- -> +", "Killed", null, 117),
                    ("4", "Comparison", "ignored", "Ignored", null, 120),
                    ("5", "Comparison", "invalid", "CompileError", null, 121),
                    ("6", "Comparison", "crash", "RuntimeError", null, 122)
                ],
                testNames: ["Aion.Test.TimeSeriesTest.Alpha"]));

            return (0, "done", "");
        });

        var sut = new MutatoCheckRunner(processRunner);
        var check = await sut.RunMutatoAsync(new MutationCheckRequest(
            RepositoryRoot: repo.Root,
            ChangedProductionFiles: ["src/Aion/Internal/Storage/SlotWindow.cs"],
            ExplicitTargets: [],
            CoreChanged: true,
            GenericArithmeticChanged: true,
            TestOnlyChanges: false,
            CleanCoreTestBaseline: CreateCleanBaseline("Aion.Test.TimeSeriesTest.Alpha")));

        check.Outcome.Should().Be(CheckOutcome.Review);
        check.Mutation.Should().NotBeNull();
        check.Mutation!.Killed.Should().Be(1);
        check.Mutation.Survived.Should().Be(1);
        check.Mutation.Uncovered.Should().Be(1);
        check.Mutation.Ignored.Should().Be(1);
        check.Mutation.Invalid.Should().Be(1);
        check.Mutation.CrashOnly.Should().Be(1);
        check.Mutation.Timeout.Should().Be(0);
        check.Details.Should().Contain(d => d.Contains("SlotWindow.cs:118") && d.Contains(">= -> >"));
    }

    [Fact]
    public async Task RunAsync_WhenDiscoveryOrTestIdentitiesMismatchCleanReleaseTrx_ShouldReturnIncomplete()
    {
        using var repo = new TempMutatoRepo();
        var processRunner = new ScriptedProcessRunner((_, args, workingDir) =>
        {
            if (args.Contains("--version"))
                return (0, "0.9.15+test", "");

            var jsonPath = GetOptionValue(args, "--json")!;
            var htmlPath = GetOptionValue(args, "--html")!;
            File.WriteAllText(htmlPath, "<html/>");
            File.WriteAllText(jsonPath, CreateMutatoJson(
                filePath: Path.Combine(workingDir, "src", "Aion", "Internal", "Storage", "SlotWindow.cs"),
                mutants: [("1", "Comparison", ">= -> >", "Killed", null, 118)],
                testNames: ["Aion.Test.TimeSeriesTest.Alpha", "Aion.Test.TimeSeriesTest.Unexpected"]));

            return (0, "done", "");
        });

        var sut = new MutatoCheckRunner(processRunner);
        var check = await sut.RunMutatoAsync(new MutationCheckRequest(
            RepositoryRoot: repo.Root,
            ChangedProductionFiles: ["src/Aion/Internal/Storage/SlotWindow.cs"],
            ExplicitTargets: [],
            CoreChanged: true,
            GenericArithmeticChanged: true,
            TestOnlyChanges: false,
            CleanCoreTestBaseline: CreateCleanBaseline("Aion.Test.TimeSeriesTest.Alpha", "Aion.Test.TimeSeriesTest.Missing")));

        check.Outcome.Should().Be(CheckOutcome.Incomplete);
        check.Mutation.Should().NotBeNull();
        check.Mutation!.Discovery.Should().NotBeNull();
        check.Mutation.Discovery!.Matched.Should().BeFalse();
        check.Mutation.Discovery.MissingIdentities.Should().Contain("Aion.Test.TimeSeriesTest.Missing");
        check.Mutation.Discovery.ExtraIdentities.Should().Contain("Aion.Test.TimeSeriesTest.Unexpected");
    }

    [Fact]
    public async Task RunAsync_WhenMutatoTimesOut_ShouldReturnIncompleteAndRetainLogs()
    {
        using var repo = new TempMutatoRepo();
        var outputDir = Path.Combine(repo.Root, "artifacts", "timeout-out");
        var processRunner = new ScriptedProcessRunner(async (_, args, _, ct) =>
        {
            if (args.Contains("--version"))
                return (0, "0.9.15+test", "");

            await Task.Delay(TimeSpan.FromSeconds(10), ct);
            return (0, "", "");
        });

        var sut = new MutatoCheckRunner(processRunner);
        var check = await sut.RunMutatoAsync(new MutationCheckRequest(
            RepositoryRoot: repo.Root,
            ChangedProductionFiles: ["src/Aion/Internal/Storage/SlotWindow.cs"],
            ExplicitTargets: [],
            CoreChanged: true,
            GenericArithmeticChanged: true,
            TestOnlyChanges: false,
            CleanCoreTestBaseline: CreateCleanBaseline("Aion.Test.TimeSeriesTest.Alpha"),
            OutputDirectory: outputDir,
            Timeout: TimeSpan.FromMilliseconds(80)));

        check.Outcome.Should().Be(CheckOutcome.Incomplete);
        check.Summary.Should().Contain("timed out");
        check.Mutation.Should().NotBeNull();
        check.Mutation!.ArtifactPaths.Should().NotBeEmpty();
    }

    [Fact]
    public async Task RunAsync_WhenReportIsMissing_ShouldReturnIncomplete()
    {
        using var repo = new TempMutatoRepo();
        var processRunner = new ScriptedProcessRunner((_, args, _) =>
        {
            if (args.Contains("--version"))
                return (0, "0.9.15+test", "");
            return (0, "Completed without writing report", "");
        });

        var sut = new MutatoCheckRunner(processRunner);
        var check = await sut.RunMutatoAsync(new MutationCheckRequest(
            RepositoryRoot: repo.Root,
            ChangedProductionFiles: ["src/Aion/Internal/Storage/SlotWindow.cs"],
            ExplicitTargets: [],
            CoreChanged: true,
            GenericArithmeticChanged: true,
            TestOnlyChanges: false,
            CleanCoreTestBaseline: CreateCleanBaseline("Aion.Test.TimeSeriesTest.Alpha")));

        check.Outcome.Should().Be(CheckOutcome.Incomplete);
        check.Summary.Should().Contain("report");
    }

    [Fact]
    public async Task RunAsync_WhenCleanBaselineHasKnownFailures_ShouldExcludeThoseMethodsAndVerifyRemainingIdentities()
    {
        using var repo = new TempMutatoRepo();
        IReadOnlyList<string>? observedMutatoArgs = null;

        var processRunner = new ScriptedProcessRunner((_, args, workingDir) =>
        {
            if (args.Contains("--version"))
                return (0, "0.9.15+test", "");

            observedMutatoArgs = args;
            var jsonPath = GetOptionValue(args, "--json")!;
            var htmlPath = GetOptionValue(args, "--html")!;
            File.WriteAllText(htmlPath, "<html/>");
            File.WriteAllText(jsonPath, CreateMutatoJson(
                filePath: Path.Combine(workingDir, "src", "Aion", "Internal", "Storage", "SlotWindow.cs"),
                mutants: [("1", "Comparison", ">= -> >", "Killed", null, 118)],
                testNames: ["Aion.Test.TimeSeriesTest.Alpha"]));
            return (0, "ok", "");
        });

        var baselineWithKnownFailure = new TrxParseResult(
            Counts: new TestCounts(Discovered: 3, Passed: 1, Failed: 2, Skipped: 0),
            FailedTests:
            [
                "Aion.Contracts.CalendarContractTest.MidnightAndSkippedDates(zone: \"a\")",
                "Aion.Contracts.CalendarContractTest.MidnightAndSkippedDates(zone: \"b\")"
            ],
            SummaryOutcome: "Failed",
            FailedTestEntries:
            [
                new TrxFailedTest("Aion.Contracts.CalendarContractTest.MidnightAndSkippedDates(zone: \"a\")", "tz"),
                new TrxFailedTest("Aion.Contracts.CalendarContractTest.MidnightAndSkippedDates(zone: \"b\")", "tz")
            ],
            TestNames:
            [
                "Aion.Test.TimeSeriesTest.Alpha",
                "Aion.Contracts.CalendarContractTest.MidnightAndSkippedDates(zone: \"a\")",
                "Aion.Contracts.CalendarContractTest.MidnightAndSkippedDates(zone: \"b\")"
            ]);

        var sut = new MutatoCheckRunner(processRunner);
        var check = await sut.RunMutatoAsync(new MutationCheckRequest(
            RepositoryRoot: repo.Root,
            ChangedProductionFiles: ["src/Aion/Internal/Storage/SlotWindow.cs"],
            ExplicitTargets: [],
            CoreChanged: true,
            GenericArithmeticChanged: true,
            TestOnlyChanges: false,
            CleanCoreTestBaseline: baselineWithKnownFailure,
            KnownFailures: ["CalendarContractTest.MidnightAndSkippedDates"]));

        check.Outcome.Should().Be(CheckOutcome.Pass);
        GetOptionValue(observedMutatoArgs!, "--exclude-test")
            .Should().Be("Aion.Contracts.CalendarContractTest.MidnightAndSkippedDates");
        check.Mutation!.Discovery!.Matched.Should().BeTrue();
        check.Mutation.Discovery.CleanDiscovered.Should().Be(3);
        check.Mutation.Discovery.ExpectedMutatoDiscovered.Should().Be(1);
        check.Mutation.Discovery.MutatoDiscovered.Should().Be(1);
        check.Mutation.Discovery.ExcludedKnownFailureMethods
            .Should().Equal("Aion.Contracts.CalendarContractTest.MidnightAndSkippedDates");
    }

    [Fact]
    public async Task CompositeProvider_ShouldRunMutatoAndKeepStrykerPending()
    {
        using var repo = new TempMutatoRepo();
        var processRunner = new ScriptedProcessRunner((_, args, workingDir) =>
        {
            if (args.Contains("--version"))
                return (0, "0.9.15+test", "");

            var jsonPath = GetOptionValue(args, "--json")!;
            var htmlPath = GetOptionValue(args, "--html")!;
            File.WriteAllText(htmlPath, "<html/>");
            File.WriteAllText(jsonPath, CreateMutatoJson(
                filePath: Path.Combine(workingDir, "src", "Aion", "Internal", "Operations", "NumericSpanOperations.cs"),
                mutants: [("1", "Arithmetic", "- -> +", "Killed", null, 24)],
                testNames: ["Aion.Test.TimeSeriesTest.Alpha"]));
            return (0, "ok", "");
        });

        var composite = new CompositeMutationCheckProvider(new MutatoCheckRunner(processRunner));
        var checks = await composite.RunAsync(new MutationCheckRequest(
            RepositoryRoot: repo.Root,
            ChangedProductionFiles: ["src/Aion/TimeSeriesMath.cs"],
            ExplicitTargets: [],
            CoreChanged: true,
            GenericArithmeticChanged: true,
            TestOnlyChanges: false,
            CleanCoreTestBaseline: CreateCleanBaseline("Aion.Test.TimeSeriesTest.Alpha")));

        checks.Select(c => c.Name).Should().Equal("mutation:mutato", "mutation:stryker");
        checks[0].Outcome.Should().Be(CheckOutcome.Pass);
        checks[0].Mutation!.MissingOperators.Should().Contain(m => m.Contains("AddOperator"));
        checks[1].Outcome.Should().Be(CheckOutcome.NotRun);
        checks[1].Summary.Should().Contain("Stryker.NET");
    }

    [Fact]
    public void FullVerificationRunner_ComputeOverallOutcome_ShouldNotFailPassWhenOnlyAdvisoryMutationIsNotRun()
    {
        var checks = new[]
        {
            new CheckResult("build", "Build", CheckOutcome.Pass, TimeSpan.FromSeconds(1), null, null, "ok", []),
            new CheckResult("test:Aion.Test", "Tests", CheckOutcome.Pass, TimeSpan.FromSeconds(1), null, new TestCounts(10, 10, 0, 0), "ok", []),
            new CheckResult("mutation:mutato", "Advisory Mutato", CheckOutcome.NotRun, TimeSpan.Zero, null, null, "empty scope", [])
        };

        var (overall, exitCode) = FullVerificationRunner.ComputeOverallOutcome(checks);

        overall.Should().Be(CheckOutcome.Pass);
        exitCode.Should().Be(0);
    }

    private static TrxParseResult CreateCleanBaseline(params string[] testNames) =>
        new(
            Counts: new TestCounts(Discovered: testNames.Length, Passed: testNames.Length, Failed: 0, Skipped: 0),
            FailedTests: [],
            SummaryOutcome: "Completed",
            FailedTestEntries: [],
            TestNames: testNames);

    private static string? GetOptionValue(IReadOnlyList<string> args, string option)
    {
        for (var i = 0; i < args.Count - 1; i++)
        {
            if (args[i].Equals(option, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        }

        return null;
    }

    private static string CreateMutatoJson(
        string filePath,
        IReadOnlyList<(string Id, string Mutator, string Desc, string Status, string? Reason, int Line)> mutants,
        IReadOnlyList<string> testNames)
    {
        var escapedPath = System.Text.Json.JsonEncodedText.Encode(filePath).ToString();
        var mutantEntries = mutants.Select(m =>
        {
            var reasonProp = m.Reason is null
                ? string.Empty
                : $", \"statusReason\": \"{System.Text.Json.JsonEncodedText.Encode(m.Reason)}\"";
            return $$"""
                {
                  "id": "{{m.Id}}",
                  "mutatorName": "{{m.Mutator}}",
                  "replacement": "mut",
                  "description": "{{System.Text.Json.JsonEncodedText.Encode(m.Desc)}}",
                  "status": "{{m.Status}}"{{reasonProp}},
                  "location": { "start": { "line": {{m.Line}}, "column": 1 }, "end": { "line": {{m.Line}}, "column": 10 } }
                }
                """;
        });
        var testEntries = testNames.Select((name, idx) =>
            $$"""{ "id": "t{{idx}}", "name": "{{System.Text.Json.JsonEncodedText.Encode(name)}}" }""");

        return $$"""
            {
              "schemaVersion": "1",
              "thresholds": { "high": 80, "low": 60 },
              "files": {
                "{{escapedPath}}": {
                  "language": "cs",
                  "source": "",
                  "mutants": [{{string.Join(",", mutantEntries)}}]
                }
              },
              "testFiles": {
                "tests/Aion.Test/TimeSeriesTest.cs": {
                  "tests": [{{string.Join(",", testEntries)}}]
                }
              }
            }
            """;
    }

    private sealed class ScriptedProcessRunner : IProcessRunner
    {
        private readonly Func<string, IReadOnlyList<string>, string, CancellationToken, Task<(int ExitCode, string StdOut, string StdErr)>> _handler;

        public ScriptedProcessRunner(Func<string, IReadOnlyList<string>, string, (int ExitCode, string StdOut, string StdErr)> syncHandler)
            : this((f, a, w, _) => Task.FromResult(syncHandler(f, a, w)))
        {
        }

        public ScriptedProcessRunner(Func<string, IReadOnlyList<string>, string, CancellationToken, Task<(int ExitCode, string StdOut, string StdErr)>> asyncHandler)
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
            var record = new CommandRecord(fileName, arguments.ToArray(), workingDirectory, exitCode, TimeSpan.FromMilliseconds(5));
            return new ProcessExecutionResult(record, stdOut, stdErr);
        }
    }

    private sealed class TempMutatoRepo : IDisposable
    {
        public string Root { get; } = Path.Combine(
            Directory.GetCurrentDirectory(),
            "artifacts",
            "verify-unit-test-repos",
            Guid.NewGuid().ToString("N"));

        public TempMutatoRepo()
        {
            Directory.CreateDirectory(Root);
            File.WriteAllText(Path.Combine(Root, "Aion.slnx"), "<Solution />");
            File.WriteAllText(Path.Combine(Root, "Directory.Build.props"), "<Project />");
            File.WriteAllText(Path.Combine(Root, "Directory.Packages.props"), "<Project />");
            File.WriteAllText(Path.Combine(Root, "global.json"), "{}");

            WriteFile(".config/dotnet-tools.json", """{"version":1,"isRoot":true,"tools":{"mutato":{"version":"0.9.15","commands":["mutato"],"rollForward":false}}}""");
            WriteFile("src/Aion/Aion.csproj", "<Project />");
            WriteFile("src/Aion/TimeSeriesMath.cs", "// wrapper");
            WriteFile("src/Aion/Internal/Operations/NumericSpanOperations.cs", "// ops");
            WriteFile("src/Aion/Internal/Operations/SortedArrayMath.cs", "// math");
            WriteFile("src/Aion/Internal/Storage/AdaptiveWindow.Operations.cs", "// adaptive");
            WriteFile("src/Aion/Internal/Storage/SlotWindow.cs", "// slot window");
            WriteFile("src/Aion.Assertions/Aion.Assertions.csproj", "<Project />");
            WriteFile("tests/Aion.Test/Aion.Test.csproj", "<Project />");
            WriteFile("tests/Shared/Placeholder.cs", "// shared");
            WriteFile("verification/vectors/placeholder.json", "{}");
        }

        private void WriteFile(string relativePath, string content)
        {
            var fullPath = Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            File.WriteAllText(fullPath, content);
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
                // Best-effort cleanup.
            }
        }
    }
}
