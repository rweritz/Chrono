using System.Text.Json;
using Aion.Verify.Execution;
using Aion.Verify.Models;
using Aion.Verify.Modes;
using Aion.Verify.Reporting;
using Aion.Verify.Selection;
using FluentAssertions;
using Xunit;

namespace Aion.Verify.Test;

public class StandardVerificationRunnerTest
{
    [Fact]
    public async Task RunAsync_ForCoreArithmeticChange_ShouldRunCoreAndDependentChecksAndRecordPendingMutations()
    {
        using var repo = new TempStandardRepo();
        var runner = new FakeStandardProcessRunner(repo.Root);
        var host = new FakeStandardHostEnvironment(
            executables: ["python", "bash"],
            envVars: new Dictionary<string, string?>()); // no AION_TEST_POSTGRES

        var collector = new StubGitChangeCollector(CreateChanges(committed: ["src/Aion/TimeSeriesMath.cs"], mergeBase: "4b31af842c26618893024009b1e1ea2519cf9cac"));

        var sut = new StandardVerificationRunner(
            runner,
            new StubEnvironmentProbe(),
            host,
            collector,
            new StubNotRunMutationCheckProvider());

        var report = await sut.RunAsync(new StandardVerificationRequest(
            RepositoryRoot: repo.Root,
            BaseRef: null,
            ExplicitTargets: [],
            Restore: true,
            VerifyDocPackages: false,
            KnownFailures: []));

        report.Selection.Mode.Should().Be("standard");
        report.Selection.BaseRef.Should().Be("origin/main");
        report.Selection.MergeBase.Should().Be("4b31af842c26618893024009b1e1ea2519cf9cac");
        report.Selection.IsMergeBaseVerified.Should().BeTrue();
        report.Selection.SelectedChecks.Should().NotBeNullOrEmpty();

        report.Checks.Select(c => c.Name).Should().Contain(
        [
            "restore",
            "build",
            "test:Aion.Test",
            "test:Aion.Assertions.Test",
            "test:Aion.NodaTime.Test",
            "test:Aion.NodaTime.Assertions.Test",
            "test:Aion.Formulas.Test",
            "test:Aion.EntityFrameworkCore.PostgreSQL.Test",
            "mutation:mutato",
            "mutation:stryker"
        ]);

        // PostgreSQL test blocked when AION_TEST_POSTGRES is missing
        report.Checks.Single(c => c.Name == "test:Aion.EntityFrameworkCore.PostgreSQL.Test")
            .Outcome.Should().Be(CheckOutcome.Blocked);

        // Mutations explicitly reported as NOT RUN pending #176 and #177
        report.Checks.Single(c => c.Name == "mutation:mutato").Outcome.Should().Be(CheckOutcome.NotRun);
        report.Checks.Single(c => c.Name == "mutation:stryker").Outcome.Should().Be(CheckOutcome.NotRun);

        // Every check has an explicit selection reason
        report.Checks.Should().OnlyContain(c => !string.IsNullOrWhiteSpace(c.SelectionReason));

        // Blocked PostgreSQL check makes overall outcome BLOCKED (exit 1)
        report.OverallOutcome.Should().Be(CheckOutcome.Blocked);
        report.ExitCode.Should().Be(1);
    }

    [Fact]
    public async Task RunAsync_ForAssertionsChange_ShouldPreserveAdr0006ParityAndPassWithPendingMutationDisclosed()
    {
        using var repo = new TempStandardRepo();
        var runner = new FakeStandardProcessRunner(repo.Root);
        var host = new FakeStandardHostEnvironment(["python", "bash"], new Dictionary<string, string?>());

        var collector = new StubGitChangeCollector(CreateChanges(staged: ["src/Aion.Assertions/TimeSeriesAssertions.cs"]));

        var sut = new StandardVerificationRunner(
            runner,
            new StubEnvironmentProbe(),
            host,
            collector,
            new StubNotRunMutationCheckProvider());

        var report = await sut.RunAsync(new StandardVerificationRequest(
            RepositoryRoot: repo.Root,
            BaseRef: null,
            ExplicitTargets: [],
            Restore: false,
            VerifyDocPackages: false,
            KnownFailures: []));

        report.Checks.Select(c => c.Name).Should().Contain(
        [
            "build",
            "test:Aion.Assertions.Test",
            "test:Aion.NodaTime.Assertions.Test",
            "test:Aion.Test",
            "test:Aion.NodaTime.Test",
            "mutation:mutato"
        ]);
        report.Checks.Select(c => c.Name).Should().NotContain("restore");
        report.Checks.Select(c => c.Name).Should().NotContain("test:Aion.EntityFrameworkCore.PostgreSQL.Test");

        // All executed checks pass; pending mutation is NOT RUN and disclosed in unresolved checks without failing the run
        report.OverallOutcome.Should().Be(CheckOutcome.Pass);
        report.ExitCode.Should().Be(0);
        report.GetUnresolvedChecks().Select(c => (c.Name, c.Outcome))
            .Should().Contain(("mutation:mutato", CheckOutcome.NotRun));
    }

    [Fact]
    public async Task RunAsync_ForDocsOnlyChange_ShouldRunOnlyDocsChecksAndOmitMutations()
    {
        using var repo = new TempStandardRepo();
        var runner = new FakeStandardProcessRunner(repo.Root);
        var host = new FakeStandardHostEnvironment(["python", "git"], new Dictionary<string, string?>());

        var collector = new StubGitChangeCollector(CreateChanges(unstaged: ["docs/users/getting-started.md"]));

        var sut = new StandardVerificationRunner(
            runner,
            new StubEnvironmentProbe(),
            host,
            collector,
            new StubNotRunMutationCheckProvider());

        var report = await sut.RunAsync(new StandardVerificationRequest(
            RepositoryRoot: repo.Root,
            BaseRef: null,
            ExplicitTargets: [],
            Restore: true,
            VerifyDocPackages: false,
            KnownFailures: []));

        report.Checks.Select(c => c.Name).Should().Equal("docs-tool-restore", "docs");
        report.OverallOutcome.Should().Be(CheckOutcome.Pass);
        report.ExitCode.Should().Be(0);
    }

    [Fact]
    public async Task RunAsync_ForLeanChangeWithoutLake_ShouldReportBlockedLeanAndRunFilteredLeanReferenceTest()
    {
        using var repo = new TempStandardRepo();
        var runner = new FakeStandardProcessRunner(repo.Root);
        var host = new FakeStandardHostEnvironment(["python"], new Dictionary<string, string?>()); // no lake

        var collector = new StubGitChangeCollector(CreateChanges(committed: ["verification/Aion/Core.lean"]));

        var sut = new StandardVerificationRunner(
            runner,
            new StubEnvironmentProbe(),
            host,
            collector,
            new StubNotRunMutationCheckProvider());

        var report = await sut.RunAsync(new StandardVerificationRequest(
            RepositoryRoot: repo.Root,
            BaseRef: null,
            ExplicitTargets: [],
            Restore: false,
            VerifyDocPackages: false,
            KnownFailures: []));

        report.Checks.Single(c => c.Name == "lean-build").Outcome.Should().Be(CheckOutcome.Blocked);
        report.Checks.Single(c => c.Name == "lean-vectors").Outcome.Should().Be(CheckOutcome.Blocked);

        var leanRef = report.Checks.Single(c => c.Name == "test:Aion.Test");
        leanRef.Outcome.Should().Be(CheckOutcome.Pass);
        leanRef.Command!.Arguments.Should().Contain("FullyQualifiedName~LeanReferenceTest");

        report.OverallOutcome.Should().Be(CheckOutcome.Blocked);
        report.ExitCode.Should().Be(1);
    }

    [Fact]
    public async Task RunAsync_ForEmptyDiff_ShouldReturnIncompleteAndNeverFalselyPass()
    {
        using var repo = new TempStandardRepo();
        var runner = new FakeStandardProcessRunner(repo.Root);
        var host = new FakeStandardHostEnvironment(["python"], new Dictionary<string, string?>());

        var collector = new StubGitChangeCollector(CreateChanges());

        var sut = new StandardVerificationRunner(
            runner,
            new StubEnvironmentProbe(),
            host,
            collector,
            new StubNotRunMutationCheckProvider());

        var report = await sut.RunAsync(new StandardVerificationRequest(
            RepositoryRoot: repo.Root,
            BaseRef: null,
            ExplicitTargets: [],
            Restore: true,
            VerifyDocPackages: false,
            KnownFailures: []));

        report.OverallOutcome.Should().Be(CheckOutcome.Incomplete);
        report.ExitCode.Should().Be(1);
        report.Checks.Should().ContainSingle(c => c.Name == "selection" && c.Outcome == CheckOutcome.Incomplete);
        runner.Invocations.Should().BeEmpty();
    }

    [Fact]
    public async Task RunAsync_ForUnverifiedMergeBase_ShouldReturnIncompleteAndNeverSilentlyPass()
    {
        using var repo = new TempStandardRepo();
        var runner = new FakeStandardProcessRunner(repo.Root);
        var host = new FakeStandardHostEnvironment(["python"], new Dictionary<string, string?>());

        var collector = new StubGitChangeCollector(new GitChangeSet(
            BaseRef: "missing-ref",
            MergeBase: null,
            IsMergeBaseVerified: false,
            MergeBaseError: "Git base ref 'missing-ref' could not be verified.",
            CommittedFiles: [],
            StagedFiles: [],
            UnstagedFiles: [],
            UntrackedFiles: [],
            AllChangedFiles: []));

        var sut = new StandardVerificationRunner(
            runner,
            new StubEnvironmentProbe(),
            host,
            collector,
            new StubNotRunMutationCheckProvider());

        var report = await sut.RunAsync(new StandardVerificationRequest(
            RepositoryRoot: repo.Root,
            BaseRef: "missing-ref",
            ExplicitTargets: [],
            Restore: true,
            VerifyDocPackages: false,
            KnownFailures: []));

        report.OverallOutcome.Should().Be(CheckOutcome.Incomplete);
        report.ExitCode.Should().Be(1);
        report.Selection.IsMergeBaseVerified.Should().BeFalse();
        report.Checks.Should().ContainSingle(c => c.Name == "selection" && c.Outcome == CheckOutcome.Incomplete);
        report.Checks[0].Summary.Should().Contain("missing-ref");
        runner.Invocations.Should().BeEmpty();
    }

    [Fact]
    public async Task RunAsync_ForTestOnlyEditWithExplicitTarget_ShouldPassTargetsToMutationProviderAndBroadenTests()
    {
        using var repo = new TempStandardRepo();
        var runner = new FakeStandardProcessRunner(repo.Root);
        var host = new FakeStandardHostEnvironment(["python"], new Dictionary<string, string?>());
        var spyMutationProvider = new SpyMutationCheckProvider();

        var collector = new StubGitChangeCollector(CreateChanges(unstaged: ["tests/Aion.Formulas.Test/FormulaParserTest.cs"]));

        var sut = new StandardVerificationRunner(
            runner,
            new StubEnvironmentProbe(),
            host,
            collector,
            spyMutationProvider);

        var report = await sut.RunAsync(new StandardVerificationRequest(
            RepositoryRoot: repo.Root,
            BaseRef: null,
            ExplicitTargets: ["src/Aion.Formulas/FormulaParser.cs"],
            Restore: false,
            VerifyDocPackages: false,
            KnownFailures: []));

        report.Selection.ExplicitTargets.Should().Equal("src/Aion.Formulas/FormulaParser.cs");
        spyMutationProvider.LastRequest.Should().NotBeNull();
        spyMutationProvider.LastRequest!.ExplicitTargets.Should().Equal("src/Aion.Formulas/FormulaParser.cs");
        spyMutationProvider.LastRequest.TestOnlyChanges.Should().BeTrue();
        report.Checks.Should().Contain(c => c.Name == "mutation:custom" && c.Outcome == CheckOutcome.Pass);
    }

    [Fact]
    public async Task RunAsync_WhenBuildFails_ShouldBlockSelectedTestsAndNeverReuseStaleBinaries()
    {
        using var repo = new TempStandardRepo();
        var runner = new FakeStandardProcessRunner(repo.Root) { FailBuild = true };
        var host = new FakeStandardHostEnvironment(["python"], new Dictionary<string, string?>());

        var collector = new StubGitChangeCollector(CreateChanges(committed: ["src/Aion.Formulas/FormulaParser.cs"]));

        var sut = new StandardVerificationRunner(
            runner,
            new StubEnvironmentProbe(),
            host,
            collector,
            new StubNotRunMutationCheckProvider());

        var report = await sut.RunAsync(new StandardVerificationRequest(
            RepositoryRoot: repo.Root,
            BaseRef: null,
            ExplicitTargets: [],
            Restore: false,
            VerifyDocPackages: false,
            KnownFailures: []));

        report.Checks.Single(c => c.Name == "build").Outcome.Should().Be(CheckOutcome.Fail);
        report.Checks.Single(c => c.Name == "test:Aion.Formulas.Test").Outcome.Should().Be(CheckOutcome.Blocked);
        runner.Invocations.Should().NotContain(inv => inv.Contains("dotnet test", StringComparison.Ordinal));
        report.OverallOutcome.Should().Be(CheckOutcome.Fail);
        report.ExitCode.Should().Be(1);
    }

    [Fact]
    public async Task VerifyApplication_StandardMode_ShouldWriteMatchingJsonFileAndConsoleOutput()
    {
        using var repo = new TempStandardRepo();
        var runner = new FakeStandardProcessRunner(repo.Root);
        var host = new FakeStandardHostEnvironment(["python", "git"], new Dictionary<string, string?>());
        var collector = new StubGitChangeCollector(CreateChanges(committed: ["docs/users/getting-started.md"], mergeBase: "abc1234567890"));

        var probe = new StubEnvironmentProbe();
        var app = new VerifyApplication(
            new FocusedVerificationRunner(runner, probe),
            new StandardVerificationRunner(runner, probe, host, collector, new StubNotRunMutationCheckProvider()),
            new FullVerificationRunner(runner, probe, host),
            new ConsoleReportFormatter(),
            new JsonReportFormatter());

        var jsonPath = Path.Combine(repo.Root, "verify-report.json");
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        var exitCode = await app.RunAsync(
            ["standard", "--repo", repo.Root, "--json", jsonPath],
            stdout,
            stderr);

        exitCode.Should().Be(0);
        stderr.ToString().Should().BeEmpty();
        File.Exists(jsonPath).Should().BeTrue();

        var consoleText = stdout.ToString();
        var jsonText = await File.ReadAllTextAsync(jsonPath);
        using var doc = JsonDocument.Parse(jsonText);
        var root = doc.RootElement;

        root.GetProperty("overallOutcome").GetString().Should().Be("PASS");
        root.GetProperty("selection").GetProperty("mode").GetString().Should().Be("standard");
        root.GetProperty("selection").GetProperty("mergeBase").GetString().Should().Be("abc1234567890");
        consoleText.Should().Contain("abc1234567890");
        consoleText.Should().Contain("Overall: PASS (exit 0)");
    }

    [Fact]
    public async Task VerifyApplication_StandardModeWithFormatJson_ShouldEmitJsonToStdout()
    {
        using var repo = new TempStandardRepo();
        var runner = new FakeStandardProcessRunner(repo.Root);
        var host = new FakeStandardHostEnvironment(["python", "git"], new Dictionary<string, string?>());
        var collector = new StubGitChangeCollector(CreateChanges(committed: ["docs/users/getting-started.md"], mergeBase: "abc1234567890"));

        var probe = new StubEnvironmentProbe();
        var app = new VerifyApplication(
            new FocusedVerificationRunner(runner, probe),
            new StandardVerificationRunner(runner, probe, host, collector, new StubNotRunMutationCheckProvider()),
            new FullVerificationRunner(runner, probe, host),
            new ConsoleReportFormatter(),
            new JsonReportFormatter());

        var stdout = new StringWriter();
        var stderr = new StringWriter();

        var exitCode = await app.RunAsync(
            ["standard", "--repo", repo.Root, "--format", "json"],
            stdout,
            stderr);

        exitCode.Should().Be(0);
        stderr.ToString().Should().BeEmpty();
        using var doc = JsonDocument.Parse(stdout.ToString());
        doc.RootElement.GetProperty("overallOutcome").GetString().Should().Be("PASS");
        doc.RootElement.GetProperty("checks").GetArrayLength().Should().Be(2);
    }

    private static GitChangeSet CreateChanges(
        IReadOnlyList<string>? committed = null,
        IReadOnlyList<string>? staged = null,
        IReadOnlyList<string>? unstaged = null,
        IReadOnlyList<string>? untracked = null,
        string mergeBase = "abc1234")
    {
        var c = committed ?? [];
        var s = staged ?? [];
        var u = unstaged ?? [];
        var t = untracked ?? [];
        var all = c.Concat(s).Concat(u).Concat(t)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return new GitChangeSet("origin/main", mergeBase, true, null, c, s, u, t, all);
    }

    private sealed class StubEnvironmentProbe : IEnvironmentProbe
    {
        public Task<EnvironmentMetadata> ProbeAsync(string repoRoot, CancellationToken cancellationToken = default) =>
            Task.FromResult(new EnvironmentMetadata(
                Revision: "44ef308",
                Branch: "spec-151-ticket-175",
                WorkingChanges: new WorkingTreeStatus(true, false, ["M src/Aion/TimeSeriesMath.cs"]),
                SdkVersion: "10.0.405",
                OsDescription: "TestOS",
                StartedAtUtc: new DateTimeOffset(2027, 1, 1, 16, 0, 0, TimeSpan.Zero)));
    }

    private sealed class StubGitChangeCollector(GitChangeSet changeSet) : IGitChangeCollector
    {
        public Task<GitChangeSet> CollectAsync(string repoRoot, string? baseRef, CancellationToken cancellationToken = default) =>
            Task.FromResult(changeSet);
    }

    private sealed class FakeStandardHostEnvironment(
        IEnumerable<string> executables,
        IReadOnlyDictionary<string, string?> envVars) : IHostEnvironment
    {
        private readonly HashSet<string> _executables = new(executables, StringComparer.OrdinalIgnoreCase);

        public string? FindExecutable(string name) => _executables.Contains(name) ? $"/usr/bin/{name}" : null;

        public string? GetEnvironmentVariable(string name) => envVars.GetValueOrDefault(name);
    }

    private sealed class StubNotRunMutationCheckProvider : IMutationCheckProvider
    {
        public Task<IReadOnlyList<CheckResult>> RunAsync(MutationCheckRequest request, CancellationToken cancellationToken = default)
        {
            var hasTargets = request.CoreChanged ||
                request.ChangedProductionFiles.Count > 0 ||
                request.ExplicitTargets.Count > 0 ||
                request.TestOnlyChanges;

            if (!hasTargets)
                return Task.FromResult<IReadOnlyList<CheckResult>>([]);

            var checks = new List<CheckResult>
            {
                new(
                    Name: "mutation:mutato",
                    Description: "Stub Mutato check",
                    Outcome: CheckOutcome.NotRun,
                    Elapsed: TimeSpan.Zero,
                    Command: null,
                    Counts: null,
                    Summary: "Stub mutation check not run.",
                    Details: [],
                    SelectionReason: "Production or test target in scope.")
            };

            if (request.GenericArithmeticChanged)
            {
                checks.Add(new CheckResult(
                    Name: "mutation:stryker",
                    Description: "Stub Stryker check",
                    Outcome: CheckOutcome.NotRun,
                    Elapsed: TimeSpan.Zero,
                    Command: null,
                    Counts: null,
                    Summary: "Stub Stryker check not run.",
                    Details: [],
                    SelectionReason: "Generic arithmetic target in scope."));
            }

            return Task.FromResult<IReadOnlyList<CheckResult>>(checks);
        }
    }

    private sealed class SpyMutationCheckProvider : IMutationCheckProvider
    {
        public MutationCheckRequest? LastRequest { get; private set; }

        public Task<IReadOnlyList<CheckResult>> RunAsync(MutationCheckRequest request, CancellationToken cancellationToken = default)
        {
            LastRequest = request;
            return Task.FromResult<IReadOnlyList<CheckResult>>(
            [
                new CheckResult(
                    Name: "mutation:custom",
                    Description: "Custom mutation hook",
                    Outcome: CheckOutcome.Pass,
                    Elapsed: TimeSpan.FromMilliseconds(50),
                    Command: null,
                    Counts: null,
                    Summary: "Custom provider executed.",
                    Details: [],
                    SelectionReason: "Explicitly targeted production files.")
            ]);
        }
    }

    private sealed class FakeStandardProcessRunner(string repoRoot) : IProcessRunner
    {
        public bool FailBuild { get; set; }
        public List<string> Invocations { get; } = [];

        public Task<ProcessExecutionResult> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            string workingDirectory,
            CancellationToken cancellationToken = default)
        {
            var cmdLine = $"{fileName} {string.Join(' ', arguments)}";
            Invocations.Add(cmdLine);

            if (fileName == "dotnet" && arguments.Count > 0 && arguments[0] == "build" && FailBuild)
            {
                return Task.FromResult(new ProcessExecutionResult(
                    new CommandRecord(fileName, arguments, workingDirectory, 1, TimeSpan.FromMilliseconds(50)),
                    "src/Aion.Formulas/FormulaParser.cs(10,1): error CS1002: ; expected",
                    ""));
            }

            if (fileName == "dotnet" && arguments.Count > 0 && arguments[0] == "pack")
            {
                var outIdx = -1;
                for (var i = 0; i < arguments.Count - 1; i++)
                {
                    if (arguments[i] == "--output")
                    {
                        outIdx = i + 1;
                        break;
                    }
                }

                if (outIdx >= 0 && arguments.Count > 1)
                {
                    var dir = Path.IsPathRooted(arguments[outIdx])
                        ? arguments[outIdx]
                        : Path.Combine(repoRoot, arguments[outIdx]);
                    Directory.CreateDirectory(dir);
                    var pkgName = Path.GetFileNameWithoutExtension(arguments[1]);
                    File.WriteAllText(Path.Combine(dir, $"{pkgName}.0.0.1.nupkg"), "fake");
                }
            }

            if (fileName == "dotnet" && arguments.Count > 0 && arguments[0] == "test")
            {
                var resultsDirIdx = -1;
                for (var i = 0; i < arguments.Count - 1; i++)
                {
                    if (arguments[i] == "--results-directory")
                    {
                        resultsDirIdx = i + 1;
                        break;
                    }
                }

                if (resultsDirIdx >= 0)
                {
                    var dir = Path.IsPathRooted(arguments[resultsDirIdx])
                        ? arguments[resultsDirIdx]
                        : Path.Combine(repoRoot, arguments[resultsDirIdx]);
                    Directory.CreateDirectory(dir);
                    File.WriteAllText(Path.Combine(dir, "results.trx"), ValidTrxXml);
                }
            }

            return Task.FromResult(new ProcessExecutionResult(
                new CommandRecord(fileName, arguments, workingDirectory, 0, TimeSpan.FromMilliseconds(25)),
                "ok",
                ""));
        }

        private const string ValidTrxXml = """
            <?xml version="1.0" encoding="utf-8"?>
            <TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
              <ResultSummary outcome="Completed">
                <Counters total="10" executed="10" passed="10" failed="0" error="0" timeout="0" aborted="0" inconclusive="0" notExecuted="0" />
              </ResultSummary>
              <Results>
                <UnitTestResult testName="SampleTest.Passes" outcome="Passed" />
              </Results>
            </TestRun>
            """;
    }

    private sealed class TempStandardRepo : IDisposable
    {
        public string Root { get; }

        public TempStandardRepo()
        {
            Root = Path.Combine(AppContext.BaseDirectory, "aion-verify-standard-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            Directory.CreateDirectory(Path.Combine(Root, "scripts"));
            Directory.CreateDirectory(Path.Combine(Root, ".config"));
            Directory.CreateDirectory(Path.Combine(Root, "verification"));
            Directory.CreateDirectory(Path.Combine(Root, "examples", "PostgreSQL"));
            Directory.CreateDirectory(Path.Combine(Root, "src", "Aion"));
            Directory.CreateDirectory(Path.Combine(Root, "src", "Aion.Formulas"));
            Directory.CreateDirectory(Path.Combine(Root, "tests", "Aion.Test"));
            Directory.CreateDirectory(Path.Combine(Root, "tests", "Aion.Assertions.Test"));
            Directory.CreateDirectory(Path.Combine(Root, "tests", "Aion.NodaTime.Test"));
            Directory.CreateDirectory(Path.Combine(Root, "tests", "Aion.NodaTime.Assertions.Test"));
            Directory.CreateDirectory(Path.Combine(Root, "tests", "Aion.Formulas.Test"));
            Directory.CreateDirectory(Path.Combine(Root, "tests", "Aion.EntityFrameworkCore.PostgreSQL.Test"));
            Directory.CreateDirectory(Path.Combine(Root, "docs"));

            File.WriteAllText(Path.Combine(Root, "Aion.slnx"), """
                <Solution>
                  <Project Path="src/Aion/Aion.csproj" />
                  <Project Path="src/Aion.Formulas/Aion.Formulas.csproj" />
                  <Project Path="tests/Aion.Test/Aion.Test.csproj" />
                  <Project Path="tests/Aion.Assertions.Test/Aion.Assertions.Test.csproj" />
                  <Project Path="tests/Aion.NodaTime.Test/Aion.NodaTime.Test.csproj" />
                  <Project Path="tests/Aion.NodaTime.Assertions.Test/Aion.NodaTime.Assertions.Test.csproj" />
                  <Project Path="tests/Aion.Formulas.Test/Aion.Formulas.Test.csproj" />
                  <Project Path="tests/Aion.EntityFrameworkCore.PostgreSQL.Test/Aion.EntityFrameworkCore.PostgreSQL.Test.csproj" />
                </Solution>
                """);
            File.WriteAllText(Path.Combine(Root, "src", "Aion", "Aion.csproj"), "<Project />");
            File.WriteAllText(Path.Combine(Root, "src", "Aion.Formulas", "Aion.Formulas.csproj"), "<Project />");
            File.WriteAllText(Path.Combine(Root, "scripts", "check_ci.py"), "");
            File.WriteAllText(Path.Combine(Root, "scripts", "docs.py"), "");
            File.WriteAllText(Path.Combine(Root, "scripts", "verify-packages.sh"), "");
            File.WriteAllText(Path.Combine(Root, ".config", "dotnet-tools.json"), "{}");
            File.WriteAllText(Path.Combine(Root, "docs", "releases.json"), "{}");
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
