using System.Diagnostics;
using System.Text.RegularExpressions;
using Aion.Verify.Execution;
using Aion.Verify.Models;
using Aion.Verify.Mutation;
using Aion.Verify.Selection;

namespace Aion.Verify.Modes;

public sealed record StandardVerificationRequest(
    string RepositoryRoot,
    string? BaseRef,
    IReadOnlyList<string> ExplicitTargets,
    bool Restore,
    bool VerifyDocPackages,
    IReadOnlyList<string> KnownFailures,
    string? MutationOutputDirectory = null,
    TimeSpan? MutationTimeout = null);

public sealed partial class StandardVerificationRunner(
    IProcessRunner processRunner,
    IEnvironmentProbe environmentProbe,
    IHostEnvironment hostEnvironment,
    IGitChangeCollector gitChangeCollector,
    IMutationCheckProvider mutationCheckProvider)
{
    private readonly IProcessRunner _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));
    private readonly VerificationCheckExecutor _executor = new(processRunner, hostEnvironment);
    private readonly IEnvironmentProbe _environmentProbe = environmentProbe ?? throw new ArgumentNullException(nameof(environmentProbe));
    private readonly IGitChangeCollector _gitChangeCollector = gitChangeCollector ?? throw new ArgumentNullException(nameof(gitChangeCollector));
    private readonly IMutationCheckProvider _mutationCheckProvider = mutationCheckProvider ?? throw new ArgumentNullException(nameof(mutationCheckProvider));

    [GeneratedRegex(@"^@@ -\d+(?:,\d+)? \+(?<start>\d+)(?:,(?<count>\d+))? @@", RegexOptions.CultureInvariant)]
    private static partial Regex UnifiedDiffHunkRegex();

    public async Task<VerificationReport> RunAsync(
        StandardVerificationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var totalStopwatch = Stopwatch.StartNew();
        var repoRoot = Path.GetFullPath(request.RepositoryRoot);
        var environment = await _environmentProbe.ProbeAsync(repoRoot, cancellationToken);
        var changes = await _gitChangeCollector.CollectAsync(repoRoot, request.BaseRef, cancellationToken);
        var plan = ChangeImpactSelector.Select(changes, request.ExplicitTargets);

        var selection = new VerificationSelection(
            Mode: "standard",
            ProjectPath: plan.RunSolutionBuild ? "Aion.slnx" : null,
            Filter: null,
            Reason: plan.SummaryReason,
            BaseRef: changes.BaseRef,
            MergeBase: changes.MergeBase,
            IsMergeBaseVerified: changes.IsMergeBaseVerified,
            ChangedFiles: changes.AllChangedFiles,
            ExplicitTargets: plan.ExplicitTargets,
            UnmappedFiles: plan.UnmappedFiles,
            SelectedChecks: plan.Reasons,
            Broadened: plan.Broadened);

        var reasonLookup = plan.Reasons.ToDictionary(r => r.CheckName, r => r.Reason, StringComparer.OrdinalIgnoreCase);
        var checks = new List<CheckResult>();

        if (plan.HasUnverifiedMergeBase)
        {
            checks.Add(new CheckResult(
                Name: "selection",
                Description: "Diff-aware change selection and merge-base verification",
                Outcome: CheckOutcome.Incomplete,
                Elapsed: TimeSpan.Zero,
                Command: null,
                Counts: null,
                Summary: plan.SummaryReason,
                Details: ["Provide a valid base ref with --base <ref> or ensure origin/main (or main) exists locally, or run 'Aion.Verify full'."],
                SelectionReason: "Merge base must be verified before trusting diff-aware standard selection."));

            totalStopwatch.Stop();
            var (overall, exitCode) = ComputeOverallOutcome(checks);
            return new VerificationReport(environment, selection, checks, overall, totalStopwatch.Elapsed, exitCode);
        }

        if (plan.IsEmptyDiff)
        {
            checks.Add(new CheckResult(
                Name: "selection",
                Description: "Diff-aware change selection",
                Outcome: CheckOutcome.Incomplete,
                Elapsed: TimeSpan.Zero,
                Command: null,
                Counts: null,
                Summary: plan.SummaryReason,
                Details: ["No committed, staged, unstaged, or untracked changes were detected against the merge base. Pass --target <path> for targeted verification or run 'Aion.Verify full'."],
                SelectionReason: "Standard mode requires at least one changed file or explicit --target."));

            totalStopwatch.Stop();
            var (overall, exitCode) = ComputeOverallOutcome(checks);
            return new VerificationReport(environment, selection, checks, overall, totalStopwatch.Elapsed, exitCode);
        }

        var pythonCommand = _executor.ResolvePythonCommand();

        // 1. CI configuration check
        if (plan.RunConfiguration)
        {
            var configCheck = await _executor.RunConfigurationCheckAsync(repoRoot, pythonCommand, cancellationToken);
            checks.Add(WithReason(configCheck, reasonLookup));
        }

        // 2. Lean proof build & vector freshness
        if (plan.RunLean)
        {
            var (leanBuild, leanVectors) = await _executor.RunLeanChecksAsync(repoRoot, cancellationToken);
            checks.Add(WithReason(leanBuild, reasonLookup));
            checks.Add(WithReason(leanVectors, reasonLookup));
        }

        // 3. Solution restore & Release build with CI warning policy
        var buildPassed = false;
        if (plan.RunSolutionBuild)
        {
            var restorePassed = true;
            if (request.Restore)
            {
                var restoreCheck = await _executor.RunRestoreCheckAsync(repoRoot, cancellationToken);
                var restoreReason = reasonLookup.GetValueOrDefault("restore")
                    ?? "Restore NuGet packages before fresh Release solution build.";
                checks.Add(restoreCheck with { SelectionReason = restoreReason });
                restorePassed = restoreCheck.Outcome == CheckOutcome.Pass;
            }

            var buildCheck = await _executor.RunBuildCheckAsync(
                repoRoot,
                restorePassed,
                cancellationToken,
                noRestore: true);
            checks.Add(WithReason(buildCheck, reasonLookup));
            buildPassed = buildCheck.Outcome == CheckOutcome.Pass;
        }

        // 4. Package validation & isolated NuGet consumers
        var packPassed = false;
        if (plan.RunPack)
        {
            var packCheck = await _executor.RunPackCheckAsync(repoRoot, buildPassed, cancellationToken);
            checks.Add(WithReason(packCheck, reasonLookup));
            packPassed = packCheck.Outcome == CheckOutcome.Pass;
        }

        if (plan.RunPackageConsumers)
        {
            var consumerCheck = await _executor.RunPackageConsumersCheckAsync(repoRoot, buildPassed, packPassed, cancellationToken);
            checks.Add(WithReason(consumerCheck, reasonLookup));
        }

        // 5. Selected solution test projects (serial, -m:1, --no-build, discovery safeguards)
        if (plan.SelectedTestProjects.Count > 0)
        {
            var testSpecs = plan.SelectedTestProjects
                .Select(p => (p.ProjectPath, p.Filter, (string?)p.Reason))
                .ToArray();

            var testChecks = await _executor.RunTestProjectsAsync(
                repoRoot,
                testSpecs,
                buildPassed,
                request.KnownFailures,
                cancellationToken,
                noBuild: true);
            checks.AddRange(testChecks);
        }

        // 6. Aion.Verify tool test suite (outside Aion.slnx, so built fresh)
        if (plan.RunVerifyToolTests)
        {
            const string verifyTestProject = "tools/Aion.Verify.Test/Aion.Verify.Test.csproj";
            if (File.Exists(Path.Combine(repoRoot, verifyTestProject)))
            {
                var reason = reasonLookup.GetValueOrDefault("test:Aion.Verify.Test")
                    ?? "Verification tool files changed.";
                var verifyChecks = await _executor.RunTestProjectsAsync(
                    repoRoot,
                    [(verifyTestProject, null, reason)],
                    buildPassed: true,
                    request.KnownFailures,
                    cancellationToken,
                    noBuild: false);
                checks.AddRange(verifyChecks);
            }
        }

        // 7. PostgreSQL storage example
        if (plan.RunPostgresExample)
        {
            var pgExample = await _executor.RunPostgresExampleAsync(repoRoot, buildPassed, cancellationToken);
            checks.Add(WithReason(pgExample, reasonLookup));
        }

        // 8. Documentation checks
        if (plan.RunDocs)
        {
            var docsToolCheck = await _executor.RunDocsToolRestoreAsync(repoRoot, cancellationToken);
            checks.Add(WithReason(docsToolCheck, reasonLookup));

            var docsCheck = await _executor.RunDocsCheckAsync(
                repoRoot,
                pythonCommand,
                docsToolRestored: docsToolCheck.Outcome == CheckOutcome.Pass,
                verifyDocPackages: request.VerifyDocPackages,
                cancellationToken);
            checks.Add(WithReason(docsCheck, reasonLookup));
        }

        // 9. Scoped mutation verification extension seam (#176 Mutato / #177 Stryker.NET)
        var changedLinesByFile = plan.CoreChanged && !string.IsNullOrWhiteSpace(changes.MergeBase)
            ? await CollectChangedCoreLinesAsync(repoRoot, changes.MergeBase, cancellationToken)
            : null;

        var mutationChecks = await _mutationCheckProvider.RunAsync(
            new MutationCheckRequest(
                RepositoryRoot: repoRoot,
                ChangedProductionFiles: plan.ProductionTargets,
                ExplicitTargets: plan.ExplicitTargets,
                CoreChanged: plan.CoreChanged,
                GenericArithmeticChanged: plan.GenericArithmeticChanged,
                TestOnlyChanges: plan.TestOnlyChanges,
                CleanCoreTestBaseline: _executor.LastUnfilteredCoreTrx,
                KnownFailures: request.KnownFailures,
                OutputDirectory: request.MutationOutputDirectory,
                Timeout: request.MutationTimeout,
                IsAdvisoryFullMode: false,
                ChangedLinesByFile: changedLinesByFile,
                IsFullMode: false,
                BuildPassed: !plan.RunSolutionBuild || buildPassed),
            cancellationToken);
        checks.AddRange(mutationChecks);

        totalStopwatch.Stop();
        var (overallOutcome, overallExitCode) = ComputeOverallOutcome(checks);

        return new VerificationReport(
            Environment: environment,
            Selection: selection,
            Checks: checks,
            OverallOutcome: overallOutcome,
            TotalElapsed: totalStopwatch.Elapsed,
            ExitCode: overallExitCode);
    }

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
        if (checks.Any(c => c.Outcome == CheckOutcome.Review))
            return (CheckOutcome.Review, 0);

        // Pending mutation checks (NOT RUN) are disclosed in UnresolvedChecks without failing
        // an otherwise passing standard run, provided at least one check actually ran and passed.
        if (checks.Any(c => c.Outcome == CheckOutcome.Pass))
            return (CheckOutcome.Pass, 0);

        return (CheckOutcome.Incomplete, 1);
    }

    private static CheckResult WithReason(CheckResult result, IReadOnlyDictionary<string, string> reasons)
    {
        if (!string.IsNullOrWhiteSpace(result.SelectionReason))
            return result;

        return reasons.TryGetValue(result.Name, out var reason)
            ? result with { SelectionReason = reason }
            : result;
    }

    private async Task<IReadOnlyDictionary<string, IReadOnlyList<LineRange>>?> CollectChangedCoreLinesAsync(
        string repoRoot,
        string mergeBase,
        CancellationToken cancellationToken)
    {
        try
        {
            var exec = await _processRunner.RunAsync(
                "git",
                ["diff", "--unified=0", mergeBase, "--", "src/Aion/"],
                repoRoot,
                cancellationToken);
            if (exec.Command.ExitCode != 0 || string.IsNullOrWhiteSpace(exec.StdOut))
                return null;

            return ParseChangedLineRanges(exec.StdOut);
        }
        catch
        {
            return null;
        }
    }

    internal static IReadOnlyDictionary<string, IReadOnlyList<LineRange>> ParseChangedLineRanges(string unifiedDiff)
    {
        var map = new Dictionary<string, List<LineRange>>(StringComparer.OrdinalIgnoreCase);
        string? currentFile = null;

        foreach (var rawLine in unifiedDiff.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (rawLine.StartsWith("+++ b/", StringComparison.Ordinal))
            {
                currentFile = GitChangeCollector.NormalizeRepoPath(rawLine[6..]);
                continue;
            }

            if (currentFile is null || !rawLine.StartsWith("@@ ", StringComparison.Ordinal))
                continue;

            var match = UnifiedDiffHunkRegex().Match(rawLine);
            if (!match.Success)
                continue;

            var start = int.Parse(match.Groups["start"].Value, System.Globalization.CultureInfo.InvariantCulture);
            var count = match.Groups["count"].Success
                ? int.Parse(match.Groups["count"].Value, System.Globalization.CultureInfo.InvariantCulture)
                : 1;
            var effectiveStart = Math.Max(1, start);
            var effectiveEnd = count <= 1 ? effectiveStart : effectiveStart + count - 1;

            if (!map.TryGetValue(currentFile, out var list))
            {
                list = [];
                map[currentFile] = list;
            }

            list.Add(new LineRange(effectiveStart, effectiveEnd));
        }

        return map.ToDictionary(
            kvp => kvp.Key,
            kvp => (IReadOnlyList<LineRange>)kvp.Value,
            StringComparer.OrdinalIgnoreCase);
    }
}
