using Aion.Verify.Execution;
using Aion.Verify.Models;
using Aion.Verify.Modes;
using FluentAssertions;
using Xunit;

namespace Aion.Verify.Test;

public class FullVerificationRunnerTest
{
    [Fact]
    public async Task RunAsync_ShouldExecuteAllCiChecksSeriallyAndPassWhenAllPrerequisitesSucceed()
    {
        using var repo = FakeFullRepoLayout.Create();
        var host = new FakeHostEnvironment(
            executables: ["python", "lake", "bash", "dotnet", "git"],
            envVars: new Dictionary<string, string?>
            {
                ["AION_TEST_POSTGRES"] = "Host=127.0.0.1;Database=postgres;Username=postgres;Password=local-test",
                ["AION_POSTGRES"] = "Host=127.0.0.1;Username=postgres;Password=local-test"
            });

        var runner = new FakeProcessRunner((fileName, args, workingDir) =>
        {
            if (fileName == "dotnet" && args.Count > 0 && args[0] == "pack")
            {
                var outIdx = IndexOf(args, "--output");
                if (outIdx >= 0 && outIdx + 1 < args.Count)
                {
                    var outDir = Path.IsPathRooted(args[outIdx + 1])
                        ? args[outIdx + 1]
                        : Path.Combine(workingDir, args[outIdx + 1]);
                    Directory.CreateDirectory(outDir);
                    var projectName = Path.GetFileNameWithoutExtension(args[1]);
                    File.WriteAllText(Path.Combine(outDir, $"{projectName}.0.1.0.nupkg"), "pkg");
                }

                return (0, "Packed", "");
            }

            if (fileName == "dotnet" && args.Count > 0 && args[0] == "test")
            {
                WriteTrxForCommand(workingDir, args, passed: 3, failed: 0, skipped: 0);
                return (0, "Passed!", "");
            }

            if (fileName == "bash" && args.Count > 0 && args[0].Contains("verify-packages.sh"))
            {
                return (0, "Native package contract passed\nNoda package contract passed\n", "");
            }

            return (0, "ok", "");
        });

        var sut = new FullVerificationRunner(runner, new FakeEnvironmentProbe(), host);
        var report = await sut.RunAsync(new FullVerificationRequest(
            RepositoryRoot: repo.RootPath,
            VerifyDocPackages: false,
            KnownFailures: []));

        report.OverallOutcome.Should().Be(CheckOutcome.Pass);
        report.ExitCode.Should().Be(0);
        report.Selection.Mode.Should().Be("full");

        var names = report.Checks.Select(c => c.Name).ToArray();
        names.Should().Equal(
            "configuration",
            "lean-build",
            "lean-vectors",
            "restore",
            "build",
            "pack",
            "package-consumers",
            "test:Aion.Assertions.Test",
            "test:Aion.EntityFrameworkCore.PostgreSQL.Test",
            "test:Aion.NodaTime.Assertions.Test",
            "test:Aion.Test",
            "postgres-example",
            "docs-tool-restore",
            "docs");

        report.Checks.Should().OnlyContain(c => c.Outcome == CheckOutcome.Pass);

        // Verify exact CI commands & flags
        runner.Calls.Should().Contain(c => c.FileName == "python" && c.Arguments.SequenceEqual(new[] { "scripts/check_ci.py" }));
        runner.Calls.Should().Contain(c => c.FileName == "lake" && c.Arguments.SequenceEqual(new[] { "build" }) && c.WorkingDirectory == Path.Combine(repo.RootPath, "verification"));
        runner.Calls.Should().Contain(c => c.FileName == "lake" && c.Arguments.SequenceEqual(new[] { "exe", "vectors", "--check" }) && c.WorkingDirectory == Path.Combine(repo.RootPath, "verification"));
        runner.Calls.Should().Contain(c => c.FileName == "dotnet" && c.Arguments.SequenceEqual(new[] { "restore", "Aion.slnx" }));
        runner.Calls.Should().Contain(c => c.FileName == "dotnet" && c.Arguments.SequenceEqual(new[] { "build", "Aion.slnx", "--no-restore", "-c", "Release", "-p:TreatWarningsAsErrors=true", "-p:WarningsNotAsErrors=CS1591" }));
        runner.Calls.Where(c => c.FileName == "dotnet" && c.Arguments[0] == "pack").Should().HaveCount(2);
        runner.Calls.Where(c => c.FileName == "dotnet" && c.Arguments[0] == "pack")
            .Should().OnlyContain(c => c.Arguments.Contains("--no-build") && c.Arguments.Contains("-c") && c.Arguments.Contains("Release"));
        runner.Calls.Should().Contain(c => c.FileName == "bash" && c.Arguments.SequenceEqual(new[] { "scripts/verify-packages.sh" }));

        var testCalls = runner.Calls.Where(c => c.FileName == "dotnet" && c.Arguments[0] == "test").ToList();
        testCalls.Should().HaveCount(4);
        testCalls.Should().OnlyContain(c =>
            c.Arguments.Contains("-m:1") &&
            c.Arguments.Contains("--no-build") &&
            c.Arguments.Contains("-c") &&
            c.Arguments.Contains("Release") &&
            c.Arguments.Contains("RunConfiguration.TreatNoTestsAsError=true"));

        runner.Calls.Should().Contain(c => c.FileName == "dotnet" && c.Arguments.SequenceEqual(new[] { "run", "--project", "examples/PostgreSQL", "--no-build", "-c", "Release" }));
        runner.Calls.Should().Contain(c => c.FileName == "dotnet" && c.Arguments.SequenceEqual(new[] { "tool", "restore" }));
        runner.Calls.Should().Contain(c => c.FileName == "python" && c.Arguments.SequenceEqual(new[] { "scripts/docs.py" }));

        report.Checks.Where(c => c.Name.StartsWith("test:", StringComparison.Ordinal))
            .Sum(c => c.Counts!.Discovered).Should().Be(12);
    }

    [Fact]
    public async Task RunAsync_ShouldReportBlockedPrerequisitesWhileRunningIndependentChecksAndNeverPass()
    {
        using var repo = FakeFullRepoLayout.Create();
        var host = new FakeHostEnvironment(
            executables: ["python", "bash", "dotnet", "git"],
            envVars: new Dictionary<string, string?>());

        var runner = CreatePassingRunner();
        var sut = new FullVerificationRunner(runner, new FakeEnvironmentProbe(), host);

        var report = await sut.RunAsync(new FullVerificationRequest(
            RepositoryRoot: repo.RootPath,
            VerifyDocPackages: false,
            KnownFailures: []));

        report.OverallOutcome.Should().Be(CheckOutcome.Blocked);
        report.ExitCode.Should().Be(1);

        report.Checks.Single(c => c.Name == "lean-build").Outcome.Should().Be(CheckOutcome.Blocked);
        report.Checks.Single(c => c.Name == "lean-vectors").Outcome.Should().Be(CheckOutcome.Blocked);
        report.Checks.Single(c => c.Name == "test:Aion.EntityFrameworkCore.PostgreSQL.Test").Outcome.Should().Be(CheckOutcome.Blocked);
        report.Checks.Single(c => c.Name == "postgres-example").Outcome.Should().Be(CheckOutcome.Blocked);

        // Non-PostgreSQL test suites and independent checks still ran and passed.
        report.Checks.Single(c => c.Name == "configuration").Outcome.Should().Be(CheckOutcome.Pass);
        report.Checks.Single(c => c.Name == "build").Outcome.Should().Be(CheckOutcome.Pass);
        report.Checks.Single(c => c.Name == "pack").Outcome.Should().Be(CheckOutcome.Pass);
        report.Checks.Single(c => c.Name == "package-consumers").Outcome.Should().Be(CheckOutcome.Pass);
        report.Checks.Single(c => c.Name == "test:Aion.Test").Outcome.Should().Be(CheckOutcome.Pass);
        report.Checks.Single(c => c.Name == "test:Aion.Assertions.Test").Outcome.Should().Be(CheckOutcome.Pass);
        report.Checks.Single(c => c.Name == "test:Aion.NodaTime.Assertions.Test").Outcome.Should().Be(CheckOutcome.Pass);
        report.Checks.Single(c => c.Name == "docs").Outcome.Should().Be(CheckOutcome.Pass);

        runner.Calls.Should().NotContain(c => c.FileName == "lake");
        runner.Calls.Should().NotContain(c => c.FileName == "dotnet" && c.Arguments.Any(a => a.Contains("PostgreSQL")));
    }

    [Fact]
    public async Task RunAsync_ShouldBlockDocsWhenReleaseTagIsMissingLocally()
    {
        using var repo = FakeFullRepoLayout.Create();
        var host = CreateFullHost();
        var runner = CreatePassingRunner(overrideHandler: (fileName, args, _) =>
        {
            if (fileName == "git" && args.Contains("refs/tags/Aion-v0.1.0"))
                return (1, "", "fatal: Needed a single revision");
            return null;
        });

        var sut = new FullVerificationRunner(runner, new FakeEnvironmentProbe(), host);
        var report = await sut.RunAsync(new FullVerificationRequest(repo.RootPath, VerifyDocPackages: false, KnownFailures: []));

        var docs = report.Checks.Single(c => c.Name == "docs");
        docs.Outcome.Should().Be(CheckOutcome.Blocked);
        docs.Summary.Should().Contain("Aion-v0.1.0");
        docs.Details.Should().Contain(d => d.Contains("git fetch origin --tags"));
        report.OverallOutcome.Should().Be(CheckOutcome.Blocked);
        report.ExitCode.Should().Be(1);
        runner.Calls.Should().NotContain(c => c.FileName == "python" && c.Arguments.Contains("scripts/docs.py"));
    }

    [Fact]
    public async Task RunAsync_ShouldReportBlockedForMissingPyYamlAndMissingBash()
    {
        using var repo = FakeFullRepoLayout.Create();
        var host = new FakeHostEnvironment(
            executables: ["python", "lake", "dotnet", "git"],
            envVars: new Dictionary<string, string?>
            {
                ["AION_TEST_POSTGRES"] = "Host=127.0.0.1;Database=postgres;Username=postgres;Password=local-test",
                ["AION_POSTGRES"] = "Host=127.0.0.1;Username=postgres;Password=local-test"
            });

        var runner = CreatePassingRunner(overrideHandler: (fileName, args, _) =>
        {
            if (fileName == "python" && args.Contains("scripts/check_ci.py"))
                return (1, "", "ModuleNotFoundError: No module named 'yaml'");
            return null;
        });

        var sut = new FullVerificationRunner(runner, new FakeEnvironmentProbe(), host);
        var report = await sut.RunAsync(new FullVerificationRequest(repo.RootPath, VerifyDocPackages: false, KnownFailures: []));

        report.Checks.Single(c => c.Name == "configuration").Outcome.Should().Be(CheckOutcome.Blocked);
        report.Checks.Single(c => c.Name == "package-consumers").Outcome.Should().Be(CheckOutcome.Blocked);
        report.OverallOutcome.Should().Be(CheckOutcome.Blocked);
        report.ExitCode.Should().Be(1);
    }

    [Fact]
    public async Task RunAsync_ShouldBlockAllBuildDependentChecksAndNeverReuseStaleBuildWhenBuildFails()
    {
        using var repo = FakeFullRepoLayout.Create();
        var host = CreateFullHost();
        var runner = CreatePassingRunner(overrideHandler: (fileName, args, _) =>
        {
            if (fileName == "dotnet" && args.Count > 0 && args[0] == "build")
                return (1, "src/Aion/TimeSeries.cs(10,5): error CS0103: The name 'broken' does not exist", "");
            return null;
        });

        var sut = new FullVerificationRunner(runner, new FakeEnvironmentProbe(), host);
        var report = await sut.RunAsync(new FullVerificationRequest(repo.RootPath, VerifyDocPackages: false, KnownFailures: []));

        report.OverallOutcome.Should().Be(CheckOutcome.Fail);
        report.ExitCode.Should().Be(1);

        var build = report.Checks.Single(c => c.Name == "build");
        build.Outcome.Should().Be(CheckOutcome.Fail);
        build.Details.Should().Contain(d => d.Contains("CS0103"));

        report.Checks.Single(c => c.Name == "pack").Outcome.Should().Be(CheckOutcome.Blocked);
        report.Checks.Single(c => c.Name == "package-consumers").Outcome.Should().Be(CheckOutcome.Blocked);
        report.Checks.Single(c => c.Name == "postgres-example").Outcome.Should().Be(CheckOutcome.Blocked);
        report.Checks.Where(c => c.Name.StartsWith("test:", StringComparison.Ordinal))
            .Should().HaveCount(4)
            .And.OnlyContain(c => c.Outcome == CheckOutcome.Blocked);

        // No build-dependent commands may execute after a failed build.
        runner.Calls.Should().NotContain(c => c.FileName == "dotnet" && c.Arguments[0] == "pack");
        runner.Calls.Should().NotContain(c => c.FileName == "dotnet" && c.Arguments[0] == "test");
        runner.Calls.Should().NotContain(c => c.FileName == "dotnet" && c.Arguments[0] == "run");
        runner.Calls.Should().NotContain(c => c.FileName == "bash");

        // Independent checks still ran.
        report.Checks.Single(c => c.Name == "configuration").Outcome.Should().Be(CheckOutcome.Pass);
        report.Checks.Single(c => c.Name == "lean-build").Outcome.Should().Be(CheckOutcome.Pass);
        report.Checks.Single(c => c.Name == "docs").Outcome.Should().Be(CheckOutcome.Pass);
    }

    [Fact]
    public async Task RunAsync_ShouldBlockBuildAndDownstreamChecksWhenRestoreFails()
    {
        using var repo = FakeFullRepoLayout.Create();
        var host = CreateFullHost();
        var runner = CreatePassingRunner(overrideHandler: (fileName, args, _) =>
        {
            if (fileName == "dotnet" && args.Count > 0 && args[0] == "restore")
                return (1, "error NU1301: Unable to load the service index", "");
            return null;
        });

        var sut = new FullVerificationRunner(runner, new FakeEnvironmentProbe(), host);
        var report = await sut.RunAsync(new FullVerificationRequest(repo.RootPath, VerifyDocPackages: false, KnownFailures: []));

        report.OverallOutcome.Should().Be(CheckOutcome.Fail);
        report.ExitCode.Should().Be(1);
        report.Checks.Single(c => c.Name == "restore").Outcome.Should().Be(CheckOutcome.Fail);
        report.Checks.Single(c => c.Name == "build").Outcome.Should().Be(CheckOutcome.Blocked);
        report.Checks.Single(c => c.Name == "pack").Outcome.Should().Be(CheckOutcome.Blocked);
        runner.Calls.Should().NotContain(c => c.FileName == "dotnet" && c.Arguments[0] == "build");
        runner.Calls.Should().NotContain(c => c.FileName == "dotnet" && c.Arguments[0] == "test");
    }

    [Fact]
    public async Task RunAsync_ShouldBlockLeanVectorsWhenLeanBuildFails()
    {
        using var repo = FakeFullRepoLayout.Create();
        var host = CreateFullHost();
        var runner = CreatePassingRunner(overrideHandler: (fileName, args, _) =>
        {
            if (fileName == "lake" && args.SequenceEqual(["build"]))
                return (1, "", "error: unsolved goals");
            return null;
        });

        var sut = new FullVerificationRunner(runner, new FakeEnvironmentProbe(), host);
        var report = await sut.RunAsync(new FullVerificationRequest(repo.RootPath, VerifyDocPackages: false, KnownFailures: []));

        report.OverallOutcome.Should().Be(CheckOutcome.Fail);
        report.ExitCode.Should().Be(1);
        report.Checks.Single(c => c.Name == "lean-build").Outcome.Should().Be(CheckOutcome.Fail);
        report.Checks.Single(c => c.Name == "lean-vectors").Outcome.Should().Be(CheckOutcome.Blocked);
        runner.Calls.Should().NotContain(c => c.FileName == "lake" && argsContains(c.Arguments, "vectors"));
    }

    [Fact]
    public async Task RunAsync_ShouldDistinguishKnownPreExistingFailuresWithoutTreatingThemAsPasses()
    {
        using var repo = FakeFullRepoLayout.Create();
        var host = CreateFullHost();
        var runner = CreatePassingRunner(overrideHandler: (fileName, args, workingDir) =>
        {
            if (fileName == "dotnet" && args.Count > 1 && args[0] == "test" && args[1].Contains("Aion.Test.csproj"))
            {
                WriteTrxForCommand(
                    workingDir,
                    args,
                    passed: 5,
                    failed: 2,
                    skipped: 0,
                    failedTestNames: ["Aion.Test.CalendarTest.WindowsKnownCase", "Aion.Test.MathTest.NewRegression"]);
                return (1, "Failed!", "");
            }

            return null;
        });

        var sut = new FullVerificationRunner(runner, new FakeEnvironmentProbe(), host);
        var mixedReport = await sut.RunAsync(new FullVerificationRequest(
            repo.RootPath,
            VerifyDocPackages: false,
            KnownFailures: ["WindowsKnownCase"]));

        mixedReport.OverallOutcome.Should().Be(CheckOutcome.Fail);
        mixedReport.ExitCode.Should().Be(1);
        var coreCheck = mixedReport.Checks.Single(c => c.Name == "test:Aion.Test");
        coreCheck.Outcome.Should().Be(CheckOutcome.Fail);
        coreCheck.Summary.Should().Contain("1 known/pre-existing, 1 unexpected");
        coreCheck.KnownFailures.Should().ContainSingle(k => k.Contains("WindowsKnownCase"));
        coreCheck.Details.Should().ContainSingle(d => d.Contains("NewRegression"));

        // Even when EVERY failure matches --known-failure, the suite and overall verdict MUST remain FAIL (exit 1).
        var allKnownReport = await sut.RunAsync(new FullVerificationRequest(
            repo.RootPath,
            VerifyDocPackages: false,
            KnownFailures: ["WindowsKnownCase", "NewRegression"]));

        allKnownReport.OverallOutcome.Should().Be(CheckOutcome.Fail);
        allKnownReport.ExitCode.Should().Be(1);
        var allKnownCheck = allKnownReport.Checks.Single(c => c.Name == "test:Aion.Test");
        allKnownCheck.Outcome.Should().Be(CheckOutcome.Fail);
        allKnownCheck.Summary.Should().Contain("2 known/pre-existing, 0 unexpected");
        allKnownCheck.Details.Should().BeEmpty();
        allKnownCheck.KnownFailures.Should().HaveCount(2);
    }

    [Fact]
    public async Task RunAsync_ShouldRejectSkippedOrZeroDiscoveredTestSuitesAsNonPassing()
    {
        using var repo = FakeFullRepoLayout.Create();
        var host = CreateFullHost();

        var skippedRunner = CreatePassingRunner(overrideHandler: (fileName, args, workingDir) =>
        {
            if (fileName == "dotnet" && args.Count > 1 && args[0] == "test" && args[1].Contains("Aion.Test.csproj"))
            {
                WriteTrxForCommand(workingDir, args, passed: 2, failed: 0, skipped: 1);
                return (0, "Passed with skips", "");
            }

            return null;
        });

        var skippedReport = await new FullVerificationRunner(skippedRunner, new FakeEnvironmentProbe(), host)
            .RunAsync(new FullVerificationRequest(repo.RootPath, VerifyDocPackages: false, KnownFailures: []));

        skippedReport.Checks.Single(c => c.Name == "test:Aion.Test").Outcome.Should().Be(CheckOutcome.Incomplete);
        skippedReport.OverallOutcome.Should().Be(CheckOutcome.Incomplete);
        skippedReport.ExitCode.Should().Be(1);

        var zeroDiscoveredRunner = CreatePassingRunner(overrideHandler: (fileName, args, workingDir) =>
        {
            if (fileName == "dotnet" && args.Count > 1 && args[0] == "test" && args[1].Contains("Aion.Test.csproj"))
            {
                WriteTrxForCommand(workingDir, args, passed: 0, failed: 0, skipped: 0);
                return (0, "No test is available", "");
            }

            return null;
        });

        var zeroReport = await new FullVerificationRunner(zeroDiscoveredRunner, new FakeEnvironmentProbe(), host)
            .RunAsync(new FullVerificationRequest(repo.RootPath, VerifyDocPackages: false, KnownFailures: []));

        zeroReport.Checks.Single(c => c.Name == "test:Aion.Test").Outcome.Should().Be(CheckOutcome.Fail);
        zeroReport.OverallOutcome.Should().Be(CheckOutcome.Fail);
        zeroReport.ExitCode.Should().Be(1);
    }

    [Fact]
    public async Task RunAsync_ShouldForwardVerifyDocPackagesFlagAndBlockWhenBashIsUnconfiguredWslStub()
    {
        using var repo = FakeFullRepoLayout.Create();
        var host = CreateFullHost();
        var runner = CreatePassingRunner(overrideHandler: (fileName, args, _) =>
        {
            if (fileName == "bash" && args.Contains("scripts/verify-packages.sh"))
                return (1, "Windows Subsystem for Linux has no installed distributions.", "");
            return null;
        });

        var sut = new FullVerificationRunner(runner, new FakeEnvironmentProbe(), host);
        var report = await sut.RunAsync(new FullVerificationRequest(repo.RootPath, VerifyDocPackages: true, KnownFailures: []));

        report.Checks.Single(c => c.Name == "package-consumers").Outcome.Should().Be(CheckOutcome.Blocked);
        report.OverallOutcome.Should().Be(CheckOutcome.Blocked);
        report.ExitCode.Should().Be(1);
        runner.Calls.Should().Contain(c => c.FileName == "python" && c.Arguments.SequenceEqual(new[] { "scripts/docs.py", "--verify-packages" }));
    }

    [Theory]
    [InlineData(CheckOutcome.Fail, CheckOutcome.Fail, 1)]
    [InlineData(CheckOutcome.Blocked, CheckOutcome.Blocked, 1)]
    [InlineData(CheckOutcome.Incomplete, CheckOutcome.Incomplete, 1)]
    [InlineData(CheckOutcome.Skipped, CheckOutcome.Incomplete, 1)]
    [InlineData(CheckOutcome.NotRun, CheckOutcome.Incomplete, 1)]
    public void ComputeOverallOutcome_ShouldNeverReturnPassOrZeroForPartialOrFailingEvidence(
        CheckOutcome nonPassOutcome,
        CheckOutcome expectedOverall,
        int expectedExitCode)
    {
        CheckResult[] checks =
        [
            new("a", "passing", CheckOutcome.Pass, TimeSpan.Zero, null, null, null, []),
            new("b", "partial", nonPassOutcome, TimeSpan.Zero, null, null, null, [])
        ];

        var (overall, exitCode) = FullVerificationRunner.ComputeOverallOutcome(checks);
        overall.Should().Be(expectedOverall);
        exitCode.Should().Be(expectedExitCode);
    }

    [Fact]
    public async Task RunAsync_WhenMutationProviderConfigured_ShouldRunAdvisoryFullModeCrossCheckSeparately()
    {
        using var repo = FakeFullRepoLayout.Create();
        var host = CreateFullHost();
        var runner = CreatePassingRunner();
        MutationCheckRequest? observedRequest = null;

        var provider = new StubMutationCheckProvider(req =>
        {
            observedRequest = req;
            return
            [
                new CheckResult(
                    Name: "mutation:stryker",
                    Description: "Advisory Stryker.NET 5.2.0 generic arithmetic cross-check",
                    Outcome: CheckOutcome.Review,
                    Elapsed: TimeSpan.FromSeconds(1),
                    Command: null,
                    Counts: null,
                    Summary: "Advisory review: 1 survivor",
                    Details: [])
            ];
        });

        var sut = new FullVerificationRunner(runner, new FakeEnvironmentProbe(), host, provider);
        var report = await sut.RunAsync(new FullVerificationRequest(repo.RootPath, VerifyDocPackages: false, KnownFailures: []));

        observedRequest.Should().NotBeNull();
        observedRequest!.IsFullMode.Should().BeTrue();
        observedRequest.BuildPassed.Should().BeTrue();
        report.Checks.Should().ContainSingle(c => c.Name == "mutation:stryker" && c.Outcome == CheckOutcome.Review);
        report.OverallOutcome.Should().Be(CheckOutcome.Review);
        report.ExitCode.Should().Be(0);
    }

    [Fact]
    public async Task RunAsync_ShouldNeverConsultGitDiffAndShouldEmitIdenticalMutationRequestsRegardlessOfWorkspaceChanges()
    {
        // FullVerificationRunner must not even accept an IGitChangeCollector dependency.
        typeof(FullVerificationRunner).GetConstructors()
            .Should().OnlyContain(c => c.GetParameters().All(p => p.ParameterType.Name != nameof(Aion.Verify.Selection.IGitChangeCollector)));

        using var cleanRepo = FakeFullRepoLayout.Create();
        using var modifiedRepo = FakeFullRepoLayout.Create();
        Directory.CreateDirectory(Path.Combine(modifiedRepo.RootPath, "src", "Aion"));
        File.WriteAllText(Path.Combine(modifiedRepo.RootPath, "src", "Aion", "PeriodGeometry.cs"), "// modified");

        var host = CreateFullHost();
        var observedRequests = new List<MutationCheckRequest>();
        var provider = new StubMutationCheckProvider(req =>
        {
            observedRequests.Add(req);
            return
            [
                new CheckResult("mutation:mutato", "mutato", CheckOutcome.NotRun, TimeSpan.Zero, null, null, "Not run", []),
                new CheckResult("mutation:stryker", "stryker", CheckOutcome.Pass, TimeSpan.Zero, null, null, "Passed", [])
            ];
        });

        var cleanRunner = CreatePassingRunner();
        var modifiedRunner = CreatePassingRunner();

        var sutClean = new FullVerificationRunner(cleanRunner, new FakeEnvironmentProbe(), host, provider);
        var sutModified = new FullVerificationRunner(modifiedRunner, new FakeEnvironmentProbe(), host, provider);

        await sutClean.RunAsync(new FullVerificationRequest(cleanRepo.RootPath, VerifyDocPackages: false, KnownFailures: []));
        await sutModified.RunAsync(new FullVerificationRequest(modifiedRepo.RootPath, VerifyDocPackages: false, KnownFailures: []));

        cleanRunner.Calls.Concat(modifiedRunner.Calls)
            .Should().NotContain(c =>
                c.FileName == "git" &&
                c.Arguments.Count > 0 &&
                (c.Arguments[0] == "diff" || c.Arguments[0] == "status" || c.Arguments[0] == "merge-base"));

        observedRequests.Should().HaveCount(2);
        var first = observedRequests[0];
        var second = observedRequests[1];

        first.ChangedProductionFiles.Should().BeEmpty();
        second.ChangedProductionFiles.Should().BeEmpty();
        first.ExplicitTargets.Should().Equal(second.ExplicitTargets);
        first.CoreChanged.Should().Be(second.CoreChanged);
        first.GenericArithmeticChanged.Should().BeTrue().And.Be(second.GenericArithmeticChanged);
        first.TestOnlyChanges.Should().BeFalse().And.Be(second.TestOnlyChanges);
        first.IsFullMode.Should().BeTrue().And.Be(second.IsFullMode);
        first.BuildPassed.Should().BeTrue().And.Be(second.BuildPassed);
    }

    private sealed class StubMutationCheckProvider(Func<MutationCheckRequest, IReadOnlyList<CheckResult>> handler) : IMutationCheckProvider
    {
        public Task<IReadOnlyList<CheckResult>> RunAsync(
            MutationCheckRequest request,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(handler(request));
    }

    [Fact]
    public async Task VerifyApplication_ShouldReturnExitCode2WhenFullModeRepoHasNoSolution()
    {
        using var repo = FakeFullRepoLayout.Create();
        File.Delete(Path.Combine(repo.RootPath, "Aion.slnx"));

        var app = VerifyApplication.CreateDefault();
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var exitCode = await app.RunAsync(["full", "--repo", repo.RootPath], stdout, stderr);

        exitCode.Should().Be(2);
        stderr.ToString().Should().Contain("Aion.slnx");
    }

    [Fact]
    public async Task RunAsync_ShouldRetryPackageConsumersWithIgncrWhenBashFailsOnCrlfLineEndings()
    {
        using var repo = FakeFullRepoLayout.Create();
        var host = CreateFullHost();
        var runner = CreatePassingRunner(overrideHandler: (fileName, args, _) =>
        {
            if (fileName == "bash" && args.SequenceEqual(["scripts/verify-packages.sh"]))
                return (2, "", "scripts/verify-packages.sh: line 3: set: pipefail\r: invalid option name");
            if (fileName == "bash" && args.SequenceEqual(["-o", "igncr", "scripts/verify-packages.sh"]))
                return (0, "Native package contract passed\nNoda package contract passed\n", "");
            return null;
        });

        var sut = new FullVerificationRunner(runner, new FakeEnvironmentProbe(), host);
        var report = await sut.RunAsync(new FullVerificationRequest(repo.RootPath, VerifyDocPackages: false, KnownFailures: []));

        var consumers = report.Checks.Single(c => c.Name == "package-consumers");
        consumers.Outcome.Should().Be(CheckOutcome.Pass);
        consumers.Summary.Should().Contain("2 isolated package consumer contract(s) passed");
        runner.Calls.Should().Contain(c => c.FileName == "bash" && c.Arguments.SequenceEqual(new[] { "scripts/verify-packages.sh" }));
        runner.Calls.Should().Contain(c => c.FileName == "bash" && c.Arguments.SequenceEqual(new[] { "-o", "igncr", "scripts/verify-packages.sh" }));
    }

    [Fact]
    public async Task RunAsync_ShouldInvokeResolvedBashExecutablePathAndKeepOriginalDiagnosticIfIgncrUnsupported()
    {
        using var repo = FakeFullRepoLayout.Create();
        var host = new FakeHostEnvironment(
            executables: ["python", "lake", "dotnet", "git"],
            resolvedExecutables: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["bash"] = @"C:\Program Files\Git\bin\bash.exe"
            },
            envVars: new Dictionary<string, string?>
            {
                ["AION_TEST_POSTGRES"] = "Host=127.0.0.1;Database=postgres;Username=postgres;Password=local-test",
                ["AION_POSTGRES"] = "Host=127.0.0.1;Username=postgres;Password=local-test"
            });

        var runner = CreatePassingRunner(overrideHandler: (fileName, args, _) =>
        {
            if (fileName == @"C:\Program Files\Git\bin\bash.exe" && args.SequenceEqual(["scripts/verify-packages.sh"]))
                return (2, "", "scripts/verify-packages.sh: line 3: set: pipefail\r: invalid option name");
            if (fileName == @"C:\Program Files\Git\bin\bash.exe" && args.SequenceEqual(["-o", "igncr", "scripts/verify-packages.sh"]))
                return (2, "", "/bin/bash: line 0: /bin/bash: igncr: invalid option name");
            return null;
        });

        var sut = new FullVerificationRunner(runner, new FakeEnvironmentProbe(), host);
        var report = await sut.RunAsync(new FullVerificationRequest(repo.RootPath, VerifyDocPackages: false, KnownFailures: []));

        var consumers = report.Checks.Single(c => c.Name == "package-consumers");
        consumers.Outcome.Should().Be(CheckOutcome.Fail);
        consumers.Details.Should().Contain(d => d.Contains("pipefail"));
        consumers.Details.Should().NotContain(d => d.Contains("igncr: invalid option name"));
        runner.Calls.Should().Contain(c => c.FileName == @"C:\Program Files\Git\bin\bash.exe" && c.Arguments.SequenceEqual(new[] { "scripts/verify-packages.sh" }));
    }

    [Fact]
    public async Task RunAsync_ShouldPreserveStdErrDiagnosticsEvenWhenStdOutExceedsTailLimit()
    {
        using var repo = FakeFullRepoLayout.Create();
        var host = CreateFullHost();
        var noisyStdOut = string.Join("\n", Enumerable.Range(1, 30).Select(i => $"stdout line {i}"));
        var runner = CreatePassingRunner(overrideHandler: (fileName, args, _) =>
        {
            if (fileName == "python" && args.Contains("scripts/docs.py"))
                return (1, noisyStdOut, "Traceback (most recent call last):\nOSError: [WinError 145] The directory is not empty");
            return null;
        });

        var sut = new FullVerificationRunner(runner, new FakeEnvironmentProbe(), host);
        var report = await sut.RunAsync(new FullVerificationRequest(repo.RootPath, VerifyDocPackages: false, KnownFailures: []));

        var docs = report.Checks.Single(c => c.Name == "docs");
        docs.Outcome.Should().Be(CheckOutcome.Fail);
        docs.Details.Should().Contain(d => d.Contains("OSError: [WinError 145]"));
    }

    private static bool argsContains(IReadOnlyList<string> args, string value) =>
        args.Any(a => a.Equals(value, StringComparison.Ordinal));

    private static FakeHostEnvironment CreateFullHost() =>
        new(
            executables: ["python", "lake", "bash", "dotnet", "git"],
            envVars: new Dictionary<string, string?>
            {
                ["AION_TEST_POSTGRES"] = "Host=127.0.0.1;Database=postgres;Username=postgres;Password=local-test",
                ["AION_POSTGRES"] = "Host=127.0.0.1;Username=postgres;Password=local-test"
            });

    private static FakeProcessRunner CreatePassingRunner(
        Func<string, IReadOnlyList<string>, string, (int ExitCode, string StdOut, string StdErr)?>? overrideHandler = null) =>
        new((fileName, args, workingDir) =>
        {
            if (overrideHandler is not null)
            {
                var custom = overrideHandler(fileName, args, workingDir);
                if (custom.HasValue)
                    return custom.Value;
            }

            if (fileName == "dotnet" && args.Count > 0 && args[0] == "pack")
            {
                var outIdx = IndexOf(args, "--output");
                if (outIdx >= 0 && outIdx + 1 < args.Count)
                {
                    var outDir = Path.IsPathRooted(args[outIdx + 1])
                        ? args[outIdx + 1]
                        : Path.Combine(workingDir, args[outIdx + 1]);
                    Directory.CreateDirectory(outDir);
                    var projectName = Path.GetFileNameWithoutExtension(args[1]);
                    File.WriteAllText(Path.Combine(outDir, $"{projectName}.0.1.0.nupkg"), "pkg");
                }

                return (0, "Packed", "");
            }

            if (fileName == "dotnet" && args.Count > 0 && args[0] == "test")
            {
                WriteTrxForCommand(workingDir, args, passed: 3, failed: 0, skipped: 0);
                return (0, "Passed!", "");
            }

            if (fileName == "bash" && args.Count > 0 && args[0].Contains("verify-packages.sh"))
                return (0, "Native package contract passed\nNoda package contract passed\n", "");

            return (0, "ok", "");
        });

    private static int IndexOf(IReadOnlyList<string> args, string target)
    {
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] == target)
                return i;
        }

        return -1;
    }

    private static void WriteTrxForCommand(
        string workingDir,
        IReadOnlyList<string> args,
        int passed,
        int failed,
        int skipped,
        IReadOnlyList<string>? failedTestNames = null)
    {
        var resultsIdx = IndexOf(args, "--results-directory");
        var resultsDir = resultsIdx >= 0 && resultsIdx + 1 < args.Count
            ? (Path.IsPathRooted(args[resultsIdx + 1]) ? args[resultsIdx + 1] : Path.Combine(workingDir, args[resultsIdx + 1]))
            : workingDir;
        Directory.CreateDirectory(resultsDir);

        var total = passed + failed + skipped;
        var executed = passed + failed;
        var unitResults = new List<string>();
        for (var i = 0; i < passed; i++)
            unitResults.Add($"""<UnitTestResult testName="Suite.Pass_{i}" outcome="Passed" />""");
        for (var i = 0; i < failed; i++)
        {
            var name = failedTestNames is not null && i < failedTestNames.Count
                ? failedTestNames[i]
                : $"Suite.Fail_{i}";
            unitResults.Add($"""<UnitTestResult testName="{name}" outcome="Failed"><Output><ErrorInfo><Message>Assertion failed</Message></ErrorInfo></Output></UnitTestResult>""");
        }
        for (var i = 0; i < skipped; i++)
            unitResults.Add($"""<UnitTestResult testName="Suite.Skip_{i}" outcome="NotExecuted" />""");

        var trx = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <TestRun id="1" name="run" xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
              <Results>
                {string.Join("\n    ", unitResults)}
              </Results>
              <ResultSummary outcome="{(failed > 0 ? "Failed" : "Completed")}">
                <Counters total="{total}" executed="{executed}" passed="{passed}" failed="{failed}" error="0" timeout="0" aborted="0" notExecuted="{skipped}" />
              </ResultSummary>
            </TestRun>
            """;

        File.WriteAllText(Path.Combine(resultsDir, "results.trx"), trx);
    }

    private sealed record RecordedCall(string FileName, IReadOnlyList<string> Arguments, string WorkingDirectory);

    private sealed class FakeProcessRunner(
        Func<string, IReadOnlyList<string>, string, (int ExitCode, string StdOut, string StdErr)> handler) : IProcessRunner
    {
        public List<RecordedCall> Calls { get; } = [];

        public Task<ProcessExecutionResult> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            string workingDirectory,
            CancellationToken cancellationToken = default)
        {
            var argsCopy = arguments.ToArray();
            Calls.Add(new RecordedCall(fileName, argsCopy, workingDirectory));
            var (exitCode, stdOut, stdErr) = handler(fileName, argsCopy, workingDirectory);
            var record = new CommandRecord(fileName, argsCopy, workingDirectory, exitCode, TimeSpan.FromMilliseconds(10));
            return Task.FromResult(new ProcessExecutionResult(record, stdOut, stdErr));
        }
    }

    private sealed class FakeEnvironmentProbe : IEnvironmentProbe
    {
        public Task<EnvironmentMetadata> ProbeAsync(string repositoryRoot, CancellationToken cancellationToken = default) =>
            Task.FromResult(new EnvironmentMetadata(
                Revision: "4b31af842c26618893024009b1e1ea2519cf9cac",
                Branch: "spec-151-ticket-174",
                WorkingChanges: new WorkingTreeStatus(true, true, []),
                SdkVersion: "10.0.405",
                OsDescription: "TestOS (X64)",
                StartedAtUtc: new DateTimeOffset(2027, 1, 1, 15, 0, 0, TimeSpan.Zero)));
    }

    private sealed class FakeHostEnvironment(
        IEnumerable<string> executables,
        IReadOnlyDictionary<string, string?>? envVars = null,
        IReadOnlyDictionary<string, string>? resolvedExecutables = null) : IHostEnvironment
    {
        private readonly HashSet<string> _executables = new(executables, StringComparer.OrdinalIgnoreCase);
        private readonly IReadOnlyDictionary<string, string?> _envVars = envVars ?? new Dictionary<string, string?>();
        private readonly IReadOnlyDictionary<string, string> _resolvedExecutables = resolvedExecutables ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public string? GetEnvironmentVariable(string name) =>
            _envVars.TryGetValue(name, out var value) ? value : null;

        public string? FindExecutable(string commandName)
        {
            if (_resolvedExecutables.TryGetValue(commandName, out var resolved))
                return resolved;
            return _executables.Contains(commandName) ? commandName : null;
        }
    }

    private sealed class FakeFullRepoLayout : IDisposable
    {
        public string RootPath { get; }

        private FakeFullRepoLayout(string rootPath) => RootPath = rootPath;

        public static FakeFullRepoLayout Create()
        {
            var repoRoot = FindRepoRoot();
            var root = Path.Combine(repoRoot, "artifacts", "verify-full-unit", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(root, "scripts"));
            Directory.CreateDirectory(Path.Combine(root, "verification"));
            Directory.CreateDirectory(Path.Combine(root, "src", "Aion"));
            Directory.CreateDirectory(Path.Combine(root, "src", "Aion.Assertions"));
            Directory.CreateDirectory(Path.Combine(root, "tests", "Aion.Test"));
            Directory.CreateDirectory(Path.Combine(root, "tests", "Aion.Assertions.Test"));
            Directory.CreateDirectory(Path.Combine(root, "tests", "Aion.NodaTime.Assertions.Test"));
            Directory.CreateDirectory(Path.Combine(root, "tests", "Aion.EntityFrameworkCore.PostgreSQL.Test"));
            Directory.CreateDirectory(Path.Combine(root, "examples", "PostgreSQL"));
            Directory.CreateDirectory(Path.Combine(root, ".config"));
            Directory.CreateDirectory(Path.Combine(root, "docs"));

            File.WriteAllText(Path.Combine(root, "Aion.slnx"), """
                <Solution>
                  <Folder Name="/examples/">
                    <Project Path="examples/PostgreSQL/PostgreSQL.csproj" />
                  </Folder>
                  <Project Path="src/Aion/Aion.csproj" />
                  <Project Path="src/Aion.Assertions/Aion.Assertions.csproj" />
                  <Project Path="tests/Aion.Test/Aion.Test.csproj" />
                  <Project Path="tests/Aion.Assertions.Test/Aion.Assertions.Test.csproj" />
                  <Project Path="tests/Aion.NodaTime.Assertions.Test/Aion.NodaTime.Assertions.Test.csproj" />
                  <Project Path="tests/Aion.EntityFrameworkCore.PostgreSQL.Test/Aion.EntityFrameworkCore.PostgreSQL.Test.csproj" />
                </Solution>
                """);

            File.WriteAllText(Path.Combine(root, "src", "Aion", "Aion.csproj"), "<Project />");
            File.WriteAllText(Path.Combine(root, "src", "Aion.Assertions", "Aion.Assertions.csproj"), "<Project />");
            File.WriteAllText(Path.Combine(root, "tests", "Aion.Test", "Aion.Test.csproj"), "<Project />");
            File.WriteAllText(Path.Combine(root, "tests", "Aion.Assertions.Test", "Aion.Assertions.Test.csproj"), "<Project />");
            File.WriteAllText(Path.Combine(root, "tests", "Aion.NodaTime.Assertions.Test", "Aion.NodaTime.Assertions.Test.csproj"), "<Project />");
            File.WriteAllText(Path.Combine(root, "tests", "Aion.EntityFrameworkCore.PostgreSQL.Test", "Aion.EntityFrameworkCore.PostgreSQL.Test.csproj"), "<Project />");
            File.WriteAllText(Path.Combine(root, "examples", "PostgreSQL", "PostgreSQL.csproj"), "<Project />");
            File.WriteAllText(Path.Combine(root, "scripts", "check_ci.py"), "# check_ci");
            File.WriteAllText(Path.Combine(root, "scripts", "verify-packages.sh"), "#!/usr/bin/env bash");
            File.WriteAllText(Path.Combine(root, "scripts", "docs.py"), "# docs");
            File.WriteAllText(Path.Combine(root, ".config", "dotnet-tools.json"), """{"version":1,"tools":{"docfx":{"version":"2.82.0"}}}""");
            File.WriteAllText(Path.Combine(root, "docs", "releases.json"), """{"0.1.0":"e3c20fa411a6cbf233980fdc198f5907709fc27a"}""");

            return new FakeFullRepoLayout(root);
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(RootPath))
                    Directory.Delete(RootPath, recursive: true);
            }
            catch
            {
                // Best-effort cleanup.
            }
        }

        private static string FindRepoRoot()
        {
            var current = new DirectoryInfo(AppContext.BaseDirectory);
            while (current is not null)
            {
                if (File.Exists(Path.Combine(current.FullName, "Aion.slnx")))
                    return current.FullName;
                current = current.Parent;
            }

            throw new InvalidOperationException("Could not locate repository root.");
        }
    }
}
