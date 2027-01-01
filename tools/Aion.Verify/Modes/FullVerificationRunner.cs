using System.Diagnostics;
using Aion.Verify.Execution;
using Aion.Verify.Models;
using Aion.Verify.Selection;

namespace Aion.Verify.Modes;

public sealed record FullVerificationRequest(
    string RepositoryRoot,
    bool VerifyDocPackages,
    IReadOnlyList<string> KnownFailures,
    IReadOnlyList<string>? ExplicitTargets = null,
    string? MutationOutputDirectory = null,
    TimeSpan? MutationTimeout = null);

public sealed class FullVerificationRunner(
    IProcessRunner processRunner,
    IEnvironmentProbe environmentProbe,
    IHostEnvironment hostEnvironment,
    IMutationCheckProvider? mutationCheckProvider = null,
    IGitChangeCollector? gitChangeCollector = null)
{
    private readonly VerificationCheckExecutor _executor = new(processRunner, hostEnvironment);
    private readonly IEnvironmentProbe _environmentProbe = environmentProbe ?? throw new ArgumentNullException(nameof(environmentProbe));
    private readonly IMutationCheckProvider? _mutationCheckProvider = mutationCheckProvider;
    private readonly IGitChangeCollector? _gitChangeCollector = gitChangeCollector;

    public async Task<VerificationReport> RunAsync(
        FullVerificationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var totalStopwatch = Stopwatch.StartNew();
        var repoRoot = Path.GetFullPath(request.RepositoryRoot);
        var environment = await _environmentProbe.ProbeAsync(repoRoot, cancellationToken);
        var selection = new VerificationSelection(
            Mode: "full",
            ProjectPath: "Aion.slnx",
            Filter: null,
            Reason: "Complete CI verification independent of git diff");

        var checks = new List<CheckResult>();
        var pythonCommand = _executor.ResolvePythonCommand();

        // 1. CI configuration check
        checks.Add(await _executor.RunConfigurationCheckAsync(repoRoot, pythonCommand, cancellationToken));

        // 2. Lean build and vector freshness
        var (leanBuild, leanVectors) = await _executor.RunLeanChecksAsync(repoRoot, cancellationToken);
        checks.Add(leanBuild);
        checks.Add(leanVectors);

        // 3. Solution restore and Release build with CI warning policy
        var restoreCheck = await _executor.RunRestoreCheckAsync(repoRoot, cancellationToken);
        checks.Add(restoreCheck);

        var buildCheck = await _executor.RunBuildCheckAsync(repoRoot, restorePassed: restoreCheck.Outcome == CheckOutcome.Pass, cancellationToken);
        checks.Add(buildCheck);
        var buildPassed = buildCheck.Outcome == CheckOutcome.Pass;

        // 4. Package validation and isolated NuGet consumers
        var packCheck = await _executor.RunPackCheckAsync(repoRoot, buildPassed, cancellationToken);
        checks.Add(packCheck);

        var consumerCheck = await _executor.RunPackageConsumersCheckAsync(
            repoRoot,
            buildPassed,
            packPassed: packCheck.Outcome == CheckOutcome.Pass,
            cancellationToken);
        checks.Add(consumerCheck);

        // 5. All solution test projects (serial, -m:1, discovery safeguards, PostgreSQL prerequisite check)
        var testProjects = DiscoverSolutionTestProjects(repoRoot);
        if (testProjects.Count == 0)
        {
            checks.Add(new CheckResult(
                Name: "test:solution",
                Description: "Solution test discovery (Aion.slnx)",
                Outcome: CheckOutcome.Fail,
                Elapsed: TimeSpan.Zero,
                Command: null,
                Counts: null,
                Summary: "No test projects were discovered in Aion.slnx.",
                Details: []));
        }
        else
        {
            var specs = testProjects.Select(p => (p, (string?)null, (string?)null)).ToArray();
            checks.AddRange(await _executor.RunTestProjectsAsync(repoRoot, specs, buildPassed, request.KnownFailures, cancellationToken));
        }

        // 6. PostgreSQL storage example
        checks.Add(await _executor.RunPostgresExampleAsync(repoRoot, buildPassed, cancellationToken));

        // 7. Documentation checks (dotnet tool restore + scripts/docs.py)
        var docsToolCheck = await _executor.RunDocsToolRestoreAsync(repoRoot, cancellationToken);
        checks.Add(docsToolCheck);

        checks.Add(await _executor.RunDocsCheckAsync(
            repoRoot,
            pythonCommand,
            docsToolRestored: docsToolCheck.Outcome == CheckOutcome.Pass,
            verifyDocPackages: request.VerifyDocPackages,
            cancellationToken));

        // 8. Advisory isolated Core mutation checks (#176 Mutato / #177 Stryker.NET)
        if (_mutationCheckProvider is not null)
        {
            var explicitTargets = request.ExplicitTargets ?? [];
            IReadOnlyList<string> changedCoreFiles = [];
            if (explicitTargets.Count == 0 && _gitChangeCollector is not null)
            {
                var changes = await _gitChangeCollector.CollectAsync(repoRoot, null, cancellationToken);
                if (changes.IsMergeBaseVerified)
                {
                    changedCoreFiles = changes.AllChangedFiles
                        .Where(f => f.StartsWith("src/Aion/", StringComparison.OrdinalIgnoreCase) &&
                                    f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                        .ToArray();
                }
            }

            var hasCoreScope = explicitTargets.Count > 0 || changedCoreFiles.Count > 0;
            var mutationChecks = await _mutationCheckProvider.RunAsync(
                new MutationCheckRequest(
                    RepositoryRoot: repoRoot,
                    ChangedProductionFiles: changedCoreFiles,
                    ExplicitTargets: explicitTargets,
                    CoreChanged: hasCoreScope,
                    GenericArithmeticChanged: true,
                    TestOnlyChanges: false,
                    CleanCoreTestBaseline: _executor.LastUnfilteredCoreTrx,
                    KnownFailures: request.KnownFailures,
                    OutputDirectory: request.MutationOutputDirectory,
                    Timeout: request.MutationTimeout,
                    IsAdvisoryFullMode: true,
                    IsFullMode: true,
                    BuildPassed: buildPassed),
                cancellationToken);
            checks.AddRange(mutationChecks);
        }

        totalStopwatch.Stop();
        var (overall, exitCode) = ComputeOverallOutcome(checks);

        return new VerificationReport(
            Environment: environment,
            Selection: selection,
            Checks: checks,
            OverallOutcome: overall,
            TotalElapsed: totalStopwatch.Elapsed,
            ExitCode: exitCode);
    }

    public static IReadOnlyList<string> DiscoverLibraryProjects(string repoRoot) =>
        VerificationCheckExecutor.DiscoverLibraryProjects(repoRoot);

    public static IReadOnlyList<string> DiscoverSolutionTestProjects(string repoRoot) =>
        VerificationCheckExecutor.DiscoverSolutionTestProjects(repoRoot);

    public static (CheckOutcome Overall, int ExitCode) ComputeOverallOutcome(IReadOnlyList<CheckResult> checks)
    {
        if (checks.Count == 0)
            return (CheckOutcome.Incomplete, 1);
        if (checks.Any(c => c.Outcome == CheckOutcome.Fail))
            return (CheckOutcome.Fail, 1);
        if (checks.Any(c => c.Outcome == CheckOutcome.Blocked))
            return (CheckOutcome.Blocked, 1);
        if (checks.Any(c => c.Outcome is CheckOutcome.Incomplete or CheckOutcome.Skipped))
            return (CheckOutcome.Incomplete, 1);
        if (checks.Any(c => c.Outcome == CheckOutcome.NotRun &&
                            !c.Name.StartsWith("mutation:", StringComparison.OrdinalIgnoreCase)))
        {
            return (CheckOutcome.Incomplete, 1);
        }

        if (checks.Any(c => c.Outcome == CheckOutcome.Review))
            return (CheckOutcome.Review, 0);
        return (CheckOutcome.Pass, 0);
    }
}
