using System.Diagnostics;
using Aion.Verify.Execution;
using Aion.Verify.Models;
using Aion.Verify.Mutation;
using Aion.Verify.Selection;

namespace Aion.Verify.Modes;

public sealed record AdvisoryMutationRequest(
    string RepositoryRoot,
    string? BaseRef,
    IReadOnlyList<string> ExplicitTargets,
    IReadOnlyList<string> KnownFailures,
    string? OutputDirectory = null,
    TimeSpan? Timeout = null);

/// <summary>
/// Runs the standalone advisory mutation verification pipeline used by both CI PR workflows
/// and local contributors: merge-base verification, isolated clean Release TRX baseline for
/// <c>tests/Aion.Test/Aion.Test.csproj</c>, and scoped Mutato 0.9.15 + Stryker.NET 5.2.0
/// cross-checks without enforcing a mutation score threshold.
/// </summary>
public sealed class AdvisoryMutationRunner(
    IProcessRunner processRunner,
    IEnvironmentProbe environmentProbe,
    IGitChangeCollector gitChangeCollector,
    MutatoCheckRunner mutatoRunner,
    StrykerArithmeticCheckRunner strykerRunner)
{
    private const string CoreTestProjectRelativePath = "tests/Aion.Test/Aion.Test.csproj";
    private const string BaselineTrxFileName = "aion-test-baseline.trx";
    private static readonly TimeSpan DefaultInvocationTimeout = TimeSpan.FromSeconds(180);

    private readonly IProcessRunner _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));
    private readonly IEnvironmentProbe _environmentProbe = environmentProbe ?? throw new ArgumentNullException(nameof(environmentProbe));
    private readonly IGitChangeCollector _gitChangeCollector = gitChangeCollector ?? throw new ArgumentNullException(nameof(gitChangeCollector));
    private readonly MutatoCheckRunner _mutatoRunner = mutatoRunner ?? throw new ArgumentNullException(nameof(mutatoRunner));
    private readonly StrykerArithmeticCheckRunner _strykerRunner = strykerRunner ?? throw new ArgumentNullException(nameof(strykerRunner));

    public async Task<VerificationReport> RunAsync(
        AdvisoryMutationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var totalStopwatch = Stopwatch.StartNew();
        var repoRoot = Path.GetFullPath(request.RepositoryRoot);
        var environment = await _environmentProbe.ProbeAsync(repoRoot, cancellationToken);
        var changes = await _gitChangeCollector.CollectAsync(repoRoot, request.BaseRef, cancellationToken);
        var plan = ChangeImpactSelector.Select(changes, request.ExplicitTargets);

        var hasExplicitTargets = plan.ExplicitTargets.Count > 0;

        // Collect diff line ranges for changed src/Aion/ files so both Mutato and Stryker
        // scope strictly to touched lines when no explicit --target overrides scope.
        IReadOnlyDictionary<string, IReadOnlyList<LineRange>>? changedLinesByFile = null;
        if (changes.IsMergeBaseVerified && plan.CoreChanged && !hasExplicitTargets && !string.IsNullOrWhiteSpace(changes.MergeBase))
        {
            changedLinesByFile = await CollectChangedCoreLinesAsync(repoRoot, changes.MergeBase, cancellationToken);
        }

        var strykerCandidates = hasExplicitTargets
            ? plan.ExplicitTargets
            : ExpandCandidatesWithChangedLines(plan.ProductionTargets, changedLinesByFile);
        var strykerScope = StrykerSpanResolver.Resolve(repoRoot, strykerCandidates, includeAllOperators: false);
        var hasStrykerScope = !strykerScope.IsEmpty || strykerScope.ResolutionErrors.Count > 0;
        var hasMutatoScope = hasExplicitTargets
            ? plan.ExplicitTargets.Any(IsCoreProductionTarget)
            : plan.CoreChanged;

        var selectionReason = BuildSelectionReason(changes, plan, hasMutatoScope, hasStrykerScope);
        var selection = new VerificationSelection(
            Mode: "mutation",
            ProjectPath: hasMutatoScope || hasStrykerScope ? CoreTestProjectRelativePath : null,
            Filter: null,
            Reason: selectionReason,
            BaseRef: changes.BaseRef,
            MergeBase: changes.MergeBase,
            IsMergeBaseVerified: changes.IsMergeBaseVerified,
            ChangedFiles: changes.AllChangedFiles,
            ExplicitTargets: plan.ExplicitTargets,
            UnmappedFiles: plan.UnmappedFiles,
            SelectedChecks: plan.Reasons,
            Broadened: false);

        var checks = new List<CheckResult>();

        // 1. Unverified merge base must report INCOMPLETE rather than silently succeeding.
        if (!changes.IsMergeBaseVerified)
        {
            checks.Add(new CheckResult(
                Name: "selection",
                Description: "Merge-base verification for advisory mutation scope",
                Outcome: CheckOutcome.Incomplete,
                Elapsed: TimeSpan.Zero,
                Command: null,
                Counts: null,
                Summary: changes.MergeBaseError ?? "Could not verify git merge base.",
                Details:
                [
                    "Fetch sufficient git history (for example fetch-depth: 0) or supply a valid --base <ref>."
                ],
                SelectionReason: "Advisory mutation requires a verified merge base before trusting diff-based scope."));

            totalStopwatch.Stop();
            var (incompleteOutcome, incompleteExit) = ComputeAdvisoryOutcome(checks);
            return new VerificationReport(environment, selection, checks, incompleteOutcome, totalStopwatch.Elapsed, incompleteExit);
        }

        // 2. Empty scope or test-only changes without --target report NOT RUN without building.
        if (!hasMutatoScope && !hasStrykerScope)
        {
            var isTestOnly = plan.TestOnlyChanges && !hasExplicitTargets;
            var mutatoSummary = isTestOnly
                ? "Test-only changes detected without explicit --target production files; supply --target <path> (for example --target src/Aion/Internal/Storage/SlotWindow.cs:115-129) to run scoped advisory mutation verification."
                : "No changed production C# files in src/Aion/ and no explicit --target; advisory mutation verification not run.";

            checks.Add(new CheckResult(
                Name: "mutation:mutato",
                Description: "Advisory Mutato 0.9.15 mutation check",
                Outcome: CheckOutcome.NotRun,
                Elapsed: TimeSpan.Zero,
                Command: null,
                Counts: null,
                Summary: mutatoSummary,
                Details: isTestOnly
                    ? ["Re-run with --target <src/Aion/...> to evaluate the production code exercised by these tests."]
                    : [],
                SelectionReason: selectionReason));

            checks.Add(new CheckResult(
                Name: "mutation:stryker",
                Description: "Advisory Stryker.NET 5.2.0 generic arithmetic cross-check",
                Outcome: CheckOutcome.NotRun,
                Elapsed: TimeSpan.Zero,
                Command: null,
                Counts: null,
                Summary: "No generic arithmetic files or spans in scope; Stryker.NET cross-check not run.",
                Details: [],
                SelectionReason: selectionReason));

            totalStopwatch.Stop();
            var (notRunOutcome, notRunExit) = ComputeAdvisoryOutcome(checks);
            return new VerificationReport(environment, selection, checks, notRunOutcome, totalStopwatch.Elapsed, notRunExit);
        }

        // 3. Provision retained artifact directories and run isolated clean Release baseline.
        var runId = $"{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..8]}";
        var outputRoot = string.IsNullOrWhiteSpace(request.OutputDirectory)
            ? Path.Combine(repoRoot, "artifacts", "mutation-advisory", runId)
            : Path.IsPathRooted(request.OutputDirectory)
                ? Path.GetFullPath(request.OutputDirectory)
                : Path.GetFullPath(Path.Combine(repoRoot, request.OutputDirectory));

        var baselineDir = Path.Combine(outputRoot, "baseline");
        var mutatoDir = Path.Combine(outputRoot, "mutato");
        var strykerDir = Path.Combine(outputRoot, "stryker");
        Directory.CreateDirectory(baselineDir);

        var effectiveTimeout = request.Timeout is { TotalMilliseconds: > 0 } customTimeout
            ? customTimeout
            : DefaultInvocationTimeout;

        var (buildCheck, testCheck, baselineTrx, canRunMutation) = await RunIsolatedBaselineAsync(
            repoRoot,
            baselineDir,
            runId,
            request.KnownFailures,
            cancellationToken);

        checks.Add(buildCheck);
        checks.Add(testCheck);

        if (!canRunMutation)
        {
            var reason = buildCheck.Outcome != CheckOutcome.Pass
                ? "Isolated clean Release baseline build failed; advisory mutation cannot run without a clean baseline."
                : testCheck.Outcome == CheckOutcome.Fail
                    ? "Isolated clean Release baseline tests failed; fix ordinary test failures before relying on mutation results."
                    : "Isolated clean Release TRX baseline was missing or unparseable; discovery parity cannot be verified.";

            checks.Add(hasMutatoScope
                ? CreateIncompleteMutationCheck("mutation:mutato", "Advisory Mutato 0.9.15 mutation check", reason, selectionReason)
                : CreateNotRunMutationCheck("mutation:mutato", "Advisory Mutato 0.9.15 mutation check", "No Core production files in Mutato scope.", selectionReason));

            checks.Add(hasStrykerScope
                ? CreateIncompleteMutationCheck("mutation:stryker", "Advisory Stryker.NET 5.2.0 generic arithmetic cross-check", reason, selectionReason)
                : CreateNotRunMutationCheck("mutation:stryker", "Advisory Stryker.NET 5.2.0 generic arithmetic cross-check", "No generic arithmetic files or spans in scope; Stryker.NET cross-check not run.", selectionReason));

            totalStopwatch.Stop();
            var (failedOutcome, failedExit) = ComputeAdvisoryOutcome(checks);
            return new VerificationReport(environment, selection, checks, failedOutcome, totalStopwatch.Elapsed, failedExit);
        }

        // 4. Run scoped Mutato 0.9.15.
        if (hasMutatoScope)
        {
            Directory.CreateDirectory(mutatoDir);
            var mutatoCheck = await _mutatoRunner.RunMutatoAsync(
                new MutationCheckRequest(
                    RepositoryRoot: repoRoot,
                    ChangedProductionFiles: plan.ProductionTargets,
                    ExplicitTargets: plan.ExplicitTargets,
                    CoreChanged: plan.CoreChanged,
                    GenericArithmeticChanged: hasStrykerScope,
                    TestOnlyChanges: plan.TestOnlyChanges,
                    CleanCoreTestBaseline: baselineTrx,
                    KnownFailures: request.KnownFailures,
                    OutputDirectory: mutatoDir,
                    Timeout: effectiveTimeout,
                    IsAdvisoryFullMode: false,
                    ChangedLinesByFile: changedLinesByFile,
                    IsFullMode: false,
                    BuildPassed: true),
                cancellationToken);
            checks.Add(mutatoCheck);
        }
        else
        {
            checks.Add(CreateNotRunMutationCheck(
                "mutation:mutato",
                "Advisory Mutato 0.9.15 mutation check",
                "No Core production files targeted for Mutato; Mutato check not run.",
                selectionReason));
        }

        // 6. Run scoped Stryker.NET 5.2.0 when generic arithmetic is in scope.
        if (hasStrykerScope)
        {
            Directory.CreateDirectory(strykerDir);
            var strykerReason = hasExplicitTargets
                ? $"Explicit target(s) matched generic arithmetic scope: {string.Join(", ", plan.ExplicitTargets)}."
                : "Generic arithmetic operator or delegating wrapper changed; running isolated Stryker.NET 5.2.0 cross-check.";

            var strykerCheck = await _strykerRunner.RunAsync(
                new StrykerArithmeticRequest(
                    RepositoryRoot: repoRoot,
                    CandidatePaths: strykerCandidates,
                    IncludeAllOperators: false,
                    SelectionReason: strykerReason,
                    OutputDirectory: strykerDir,
                    Timeout: effectiveTimeout),
                cancellationToken);
            checks.Add(strykerCheck);
        }
        else
        {
            checks.Add(CreateNotRunMutationCheck(
                "mutation:stryker",
                "Advisory Stryker.NET 5.2.0 generic arithmetic cross-check",
                "No generic arithmetic files or spans in scope; Stryker.NET cross-check not run.",
                selectionReason));
        }

        totalStopwatch.Stop();
        var (overallOutcome, exitCode) = ComputeAdvisoryOutcome(checks);
        return new VerificationReport(
            Environment: environment,
            Selection: selection,
            Checks: checks,
            OverallOutcome: overallOutcome,
            TotalElapsed: totalStopwatch.Elapsed,
            ExitCode: exitCode);
    }

    public static (CheckOutcome Overall, int ExitCode) ComputeAdvisoryOutcome(IReadOnlyList<CheckResult> checks)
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
        if (checks.Any(c => c.Outcome == CheckOutcome.Pass))
            return (CheckOutcome.Pass, 0);
        if (checks.All(c => c.Outcome == CheckOutcome.NotRun))
            return (CheckOutcome.NotRun, 0);

        return (CheckOutcome.Incomplete, 1);
    }

    private async Task<(CheckResult BuildCheck, CheckResult TestCheck, TrxParseResult? BaselineTrx, bool CanRunMutation)> RunIsolatedBaselineAsync(
        string repoRoot,
        string baselineDir,
        string runId,
        IReadOnlyList<string> knownFailures,
        CancellationToken cancellationToken)
    {
        var stageDir = Path.Combine(repoRoot, "artifacts", "verify-mutation-stage", $"baseline-{runId}");
        var buildLogPath = Path.Combine(baselineDir, "build.log");
        var testLogPath = Path.Combine(baselineDir, "test.log");
        var trxPath = Path.Combine(baselineDir, BaselineTrxFileName);

        Directory.CreateDirectory(stageDir);
        try
        {
            PrepareIsolatedCoreWorkspace(repoRoot, stageDir);

            // Build isolated Release tests/Aion.Test without touching repo bin/obj or artifacts/packages.
            var buildArgs = new[]
            {
                "build",
                CoreTestProjectRelativePath,
                "-c", "Release",
                "-p:TreatWarningsAsErrors=true",
                "-p:WarningsNotAsErrors=CS1591"
            };
            var buildExec = await _processRunner.RunAsync("dotnet", buildArgs, stageDir, cancellationToken);
            await File.WriteAllTextAsync(
                buildLogPath,
                FormatProcessLog(buildExec),
                CancellationToken.None);

            if (buildExec.Command.ExitCode != 0)
            {
                var failedBuild = new CheckResult(
                    Name: "baseline:build",
                    Description: "Isolated clean Release build for tests/Aion.Test/Aion.Test.csproj",
                    Outcome: CheckOutcome.Fail,
                    Elapsed: buildExec.Command.Elapsed,
                    Command: buildExec.Command,
                    Counts: null,
                    Summary: $"Isolated Release build failed (exit {buildExec.Command.ExitCode}).",
                    Details:
                    [
                        $"Build log: {buildLogPath}",
                        .. ExtractTailLines(buildExec.StdOut, buildExec.StdErr, 8)
                    ],
                    SelectionReason: "Fresh isolated Release build required before clean mutation baseline.");

                var skippedTest = new CheckResult(
                    Name: "baseline:Aion.Test",
                    Description: "Isolated clean Release VSTest TRX baseline for tests/Aion.Test/Aion.Test.csproj",
                    Outcome: CheckOutcome.Incomplete,
                    Elapsed: TimeSpan.Zero,
                    Command: null,
                    Counts: null,
                    Summary: "Clean Release baseline test run could not execute because isolated build failed.",
                    Details: [$"Build log: {buildLogPath}"],
                    SelectionReason: "Clean TRX baseline required for mutation discovery parity.");

                return (failedBuild, skippedTest, null, false);
            }

            var buildCheck = new CheckResult(
                Name: "baseline:build",
                Description: "Isolated clean Release build for tests/Aion.Test/Aion.Test.csproj",
                Outcome: CheckOutcome.Pass,
                Elapsed: buildExec.Command.Elapsed,
                Command: buildExec.Command,
                Counts: null,
                Summary: "Isolated Release build succeeded.",
                Details: [$"Build log: {buildLogPath}"],
                SelectionReason: "Fresh isolated Release build required before clean mutation baseline.");

            // Run isolated Release VSTest TRX baseline serially (-m:1) with TreatNoTestsAsError=true.
            var testArgs = new[]
            {
                "test",
                CoreTestProjectRelativePath,
                "-c", "Release",
                "--no-build",
                "-m:1",
                "--results-directory", baselineDir,
                "--logger", $"trx;LogFileName={BaselineTrxFileName}",
                "--",
                "RunConfiguration.TreatNoTestsAsError=true"
            };
            var testExec = await _processRunner.RunAsync("dotnet", testArgs, stageDir, cancellationToken);
            await File.WriteAllTextAsync(
                testLogPath,
                FormatProcessLog(testExec),
                CancellationToken.None);

            if (!File.Exists(trxPath))
            {
                var missingTrx = new CheckResult(
                    Name: "baseline:Aion.Test",
                    Description: "Isolated clean Release VSTest TRX baseline for tests/Aion.Test/Aion.Test.csproj",
                    Outcome: CheckOutcome.Incomplete,
                    Elapsed: testExec.Command.Elapsed,
                    Command: testExec.Command,
                    Counts: null,
                    Summary: $"Clean baseline TRX file was not produced (exit {testExec.Command.ExitCode}).",
                    Details:
                    [
                        $"Test log: {testLogPath}",
                        .. ExtractTailLines(testExec.StdOut, testExec.StdErr, 8)
                    ],
                    SelectionReason: "Clean TRX baseline required for mutation discovery parity.");

                return (buildCheck, missingTrx, null, false);
            }

            TrxParseResult parsedTrx;
            try
            {
                parsedTrx = TrxReportParser.ParseFile(trxPath);
            }
            catch (Exception ex)
            {
                var corruptTrx = new CheckResult(
                    Name: "baseline:Aion.Test",
                    Description: "Isolated clean Release VSTest TRX baseline for tests/Aion.Test/Aion.Test.csproj",
                    Outcome: CheckOutcome.Incomplete,
                    Elapsed: testExec.Command.Elapsed,
                    Command: testExec.Command,
                    Counts: null,
                    Summary: $"Clean baseline TRX file could not be parsed: {ex.Message}",
                    Details: [$"TRX: {trxPath}", $"Test log: {testLogPath}"],
                    SelectionReason: "Clean TRX baseline required for mutation discovery parity.");

                return (buildCheck, corruptTrx, null, false);
            }

            var counts = parsedTrx.Counts;
            if (counts.Discovered == 0)
            {
                var emptyTrx = new CheckResult(
                    Name: "baseline:Aion.Test",
                    Description: "Isolated clean Release VSTest TRX baseline for tests/Aion.Test/Aion.Test.csproj",
                    Outcome: CheckOutcome.Incomplete,
                    Elapsed: testExec.Command.Elapsed,
                    Command: testExec.Command,
                    Counts: counts,
                    Summary: "Clean baseline discovered 0 tests; mutation discovery parity cannot be established.",
                    Details: [$"TRX: {trxPath}", $"Test log: {testLogPath}"],
                    SelectionReason: "Clean TRX baseline required for mutation discovery parity.");

                return (buildCheck, emptyTrx, null, false);
            }

            var matchedKnown = new List<string>();
            var unexpectedFailures = new List<string>();
            foreach (var failedName in parsedTrx.FailedTests)
            {
                if (knownFailures.Any(pattern => failedName.Contains(pattern, StringComparison.OrdinalIgnoreCase)))
                    matchedKnown.Add(failedName);
                else
                    unexpectedFailures.Add(failedName);
            }

            if (unexpectedFailures.Count > 0 || (testExec.Command.ExitCode != 0 && matchedKnown.Count == 0))
            {
                var details = new List<string>
                {
                    $"TRX: {trxPath}",
                    $"Test log: {testLogPath}"
                };
                details.AddRange(unexpectedFailures.Take(10).Select(f => $"Failed: {f}"));

                var failedTest = new CheckResult(
                    Name: "baseline:Aion.Test",
                    Description: "Isolated clean Release VSTest TRX baseline for tests/Aion.Test/Aion.Test.csproj",
                    Outcome: CheckOutcome.Fail,
                    Elapsed: testExec.Command.Elapsed,
                    Command: testExec.Command,
                    Counts: counts,
                    Summary: $"Clean baseline failed ({counts.Failed} failed, {counts.Passed}/{counts.Discovered} passed).",
                    Details: details,
                    KnownFailures: matchedKnown.Count > 0 ? matchedKnown : null,
                    SelectionReason: "Clean TRX baseline required for mutation discovery parity.");

                return (buildCheck, failedTest, parsedTrx, false);
            }

            if (matchedKnown.Count > 0)
            {
                var knownFailTest = new CheckResult(
                    Name: "baseline:Aion.Test",
                    Description: "Isolated clean Release VSTest TRX baseline for tests/Aion.Test/Aion.Test.csproj",
                    Outcome: CheckOutcome.Fail,
                    Elapsed: testExec.Command.Elapsed,
                    Command: testExec.Command,
                    Counts: counts,
                    Summary: $"Baseline reported {matchedKnown.Count} explicitly allowed known failure(s) ({counts.Passed}/{counts.Discovered} passed); continuing advisory mutation with known-failure exclusions.",
                    Details: [$"TRX: {trxPath}", $"Test log: {testLogPath}"],
                    KnownFailures: matchedKnown,
                    SelectionReason: "Clean TRX baseline required for mutation discovery parity.");

                return (buildCheck, knownFailTest, parsedTrx, true);
            }

            var passedTest = new CheckResult(
                Name: "baseline:Aion.Test",
                Description: "Isolated clean Release VSTest TRX baseline for tests/Aion.Test/Aion.Test.csproj",
                Outcome: CheckOutcome.Pass,
                Elapsed: testExec.Command.Elapsed,
                Command: testExec.Command,
                Counts: counts,
                Summary: $"Clean baseline passed ({counts.Passed}/{counts.Discovered} tests).",
                Details: [$"TRX: {trxPath}", $"Test log: {testLogPath}"],
                SelectionReason: "Clean TRX baseline required for mutation discovery parity.");

            return (buildCheck, passedTest, parsedTrx, true);
        }
        finally
        {
            TryDeleteDirectory(stageDir);
        }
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

            return StandardVerificationRunner.ParseChangedLineRanges(exec.StdOut);
        }
        catch
        {
            return null;
        }
    }

    private static string BuildSelectionReason(
        GitChangeSet changes,
        ChangeImpactPlan plan,
        bool hasMutatoScope,
        bool hasStrykerScope)
    {
        if (!changes.IsMergeBaseVerified)
            return changes.MergeBaseError ?? "Merge base could not be verified.";

        if (plan.ExplicitTargets.Count > 0)
            return $"Explicit advisory mutation target(s): {string.Join(", ", plan.ExplicitTargets)}.";

        if (hasMutatoScope && hasStrykerScope)
            return "Changed Core production code includes generic arithmetic; running isolated baseline, Mutato 0.9.15, and Stryker.NET 5.2.0.";

        if (hasMutatoScope)
            return "Changed Core production code under src/Aion/; running isolated baseline and scoped Mutato 0.9.15.";

        if (hasStrykerScope)
            return "Changed generic arithmetic code; running isolated baseline and scoped Stryker.NET 5.2.0.";

        if (plan.TestOnlyChanges)
            return "Only test files changed and no --target production files were supplied.";

        return "No Core production C# files changed against merge base and no --target supplied.";
    }

    private static IReadOnlyList<string> ExpandCandidatesWithChangedLines(
        IReadOnlyList<string> productionTargets,
        IReadOnlyDictionary<string, IReadOnlyList<LineRange>>? changedLinesByFile)
    {
        if (changedLinesByFile is null || changedLinesByFile.Count == 0)
            return productionTargets;

        var expanded = new List<string>();
        foreach (var path in productionTargets)
        {
            var normalized = GitChangeCollector.NormalizeRepoPath(path);
            if (changedLinesByFile.TryGetValue(normalized, out var ranges) && ranges.Count > 0)
            {
                foreach (var range in ranges)
                    expanded.Add($"{normalized}:{range.Start}-{range.End}");
            }
            else
            {
                expanded.Add(normalized);
            }
        }

        return expanded;
    }

    private static bool IsCoreProductionTarget(string rawTarget)
    {
        if (string.IsNullOrWhiteSpace(rawTarget))
            return false;

        var trimmed = rawTarget.Trim();
        var searchStart = trimmed.Length >= 2 && trimmed[1] == ':' ? 2 : 0;
        var colon = trimmed.IndexOf(':', searchStart);
        var pathOnly = colon > searchStart ? trimmed[..colon] : trimmed;
        var normalized = GitChangeCollector.NormalizeRepoPath(pathOnly).TrimEnd('/');
        return normalized.Equals("src/Aion", StringComparison.OrdinalIgnoreCase) ||
               normalized.StartsWith("src/Aion/", StringComparison.OrdinalIgnoreCase);
    }

    private static CheckResult CreateIncompleteMutationCheck(string name, string description, string summary, string selectionReason) =>
        new(
            Name: name,
            Description: description,
            Outcome: CheckOutcome.Incomplete,
            Elapsed: TimeSpan.Zero,
            Command: null,
            Counts: null,
            Summary: summary,
            Details: [],
            SelectionReason: selectionReason);

    private static CheckResult CreateNotRunMutationCheck(string name, string description, string summary, string selectionReason) =>
        new(
            Name: name,
            Description: description,
            Outcome: CheckOutcome.NotRun,
            Elapsed: TimeSpan.Zero,
            Command: null,
            Counts: null,
            Summary: summary,
            Details: [],
            SelectionReason: selectionReason);

    private static void PrepareIsolatedCoreWorkspace(string repoRoot, string workspaceDir)
    {
        string[] rootFiles =
        [
            "Directory.Build.props",
            "Directory.Packages.props",
            "global.json",
            "README.md"
        ];

        foreach (var file in rootFiles)
        {
            var src = Path.Combine(repoRoot, file);
            if (File.Exists(src))
                File.Copy(src, Path.Combine(workspaceDir, file), overwrite: true);
        }

        string[] directories =
        [
            ".config",
            Path.Combine("src", "Aion"),
            Path.Combine("src", "Aion.Assertions"),
            Path.Combine("tests", "Aion.Test"),
            Path.Combine("tests", "Shared"),
            Path.Combine("verification", "vectors")
        ];

        foreach (var relativeDir in directories)
        {
            var srcDir = Path.Combine(repoRoot, relativeDir);
            if (Directory.Exists(srcDir))
                CopyDirectorySkippingBuildOutputs(srcDir, Path.Combine(workspaceDir, relativeDir));
        }
    }

    private static void CopyDirectorySkippingBuildOutputs(string sourceDir, string destinationDir)
    {
        Directory.CreateDirectory(destinationDir);

        foreach (var file in Directory.EnumerateFiles(sourceDir))
        {
            var destFile = Path.Combine(destinationDir, Path.GetFileName(file));
            File.Copy(file, destFile, overwrite: true);
        }

        foreach (var dir in Directory.EnumerateDirectories(sourceDir))
        {
            var name = Path.GetFileName(dir);
            if (name.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("obj", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            CopyDirectorySkippingBuildOutputs(dir, Path.Combine(destinationDir, name));
        }
    }

    private static string FormatProcessLog(ProcessExecutionResult result) =>
        $"Command: {result.Command.CommandLine}\nExitCode: {result.Command.ExitCode}\nElapsed: {result.Command.Elapsed.TotalSeconds:F3}s\n\n--- STDOUT ---\n{result.StdOut}\n\n--- STDERR ---\n{result.StdErr}\n";

    private static IReadOnlyList<string> ExtractTailLines(string stdOut, string stdErr, int maxLines)
    {
        var combined = string.Join('\n', new[] { stdOut, stdErr }.Where(s => !string.IsNullOrWhiteSpace(s)));
        return combined
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .TakeLast(maxLines)
            .ToArray();
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Best-effort cleanup of disposable baseline staging directory.
        }
    }
}
