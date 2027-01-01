using System.Diagnostics;
using Aion.Verify.Execution;
using Aion.Verify.Models;

namespace Aion.Verify.Mutation;

public sealed class MutatoCheckRunner(IProcessRunner processRunner, int maxWorkers = MutatoCheckRunner.DefaultMaxWorkers)
    : IMutationCheckProvider
{
    public const string CoreProductionProject = "src/Aion/Aion.csproj";
    public const string CoreTestProject = "tests/Aion.Test/Aion.Test.csproj";
    public const int DefaultMaxWorkers = 2;
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(3);

    private static readonly string[] StagedRootFiles =
    [
        "Directory.Build.props",
        "Directory.Packages.props",
        "global.json",
        ".editorconfig"
    ];

    private static readonly string[] StagedDirectories =
    [
        ".config",
        "src/Aion",
        "src/Aion.Assertions",
        "tests/Aion.Test",
        "tests/Shared",
        "verification/vectors"
    ];

    private static readonly HashSet<string> ExcludedDirectoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin",
        "obj",
        ".mutato",
        "TestResults",
        "artifacts",
        ".git"
    };

    private readonly IProcessRunner _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));
    private readonly int _workers = Math.Clamp(maxWorkers, 1, DefaultMaxWorkers);

    public async Task<IReadOnlyList<CheckResult>> RunAsync(
        MutationCheckRequest request,
        CancellationToken cancellationToken = default)
    {
        var check = await RunMutatoAsync(request, cancellationToken);
        return [check];
    }

    public async Task<CheckResult> RunMutatoAsync(
        MutationCheckRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        const string checkName = "mutation:mutato";
        var description = request.IsAdvisoryFullMode
            ? "Advisory isolated Mutato 0.9.15 Core mutation check (full mode)"
            : "Isolated Mutato 0.9.15 Core mutation check";

        var repoRoot = Path.GetFullPath(request.RepositoryRoot);
        var candidatePaths = BuildCandidatePaths(request);
        var targetSelection = MutatoTargetResolver.Resolve(repoRoot, candidatePaths, request.ChangedLinesByFile);

        var selectionReason = BuildSelectionReason(request, targetSelection);

        if (targetSelection.MutatoFileFilters.Count == 0)
        {
            var summary = request.TestOnlyChanges && request.ExplicitTargets.Count == 0
                ? "Not run: test-only change with no Core --target specified."
                : "Not run: empty Core mutation scope (no changed Core C# files or Core --target).";

            return new CheckResult(
                Name: checkName,
                Description: description,
                Outcome: CheckOutcome.NotRun,
                Elapsed: TimeSpan.Zero,
                Command: null,
                Counts: null,
                Summary: summary,
                Details: [],
                SelectionReason: selectionReason);
        }

        var stopwatch = Stopwatch.StartNew();

        // 1. Verify pinned local Mutato tool availability.
        var toolCheck = await VerifyMutatoAvailableAsync(repoRoot, cancellationToken);
        if (!toolCheck.Available)
        {
            stopwatch.Stop();
            return new CheckResult(
                Name: checkName,
                Description: description,
                Outcome: CheckOutcome.Blocked,
                Elapsed: stopwatch.Elapsed,
                Command: toolCheck.Command,
                Counts: null,
                Summary: toolCheck.Summary,
                Details: toolCheck.Details,
                SelectionReason: selectionReason);
        }

        // 2. Obtain clean Release baseline TRX for discovery and test-identity verification.
        var baseline = request.CleanCoreTestBaseline;
        if (baseline is null)
        {
            var baselineResult = await CollectCleanReleaseBaselineAsync(repoRoot, cancellationToken);
            if (baselineResult.Parsed is null)
            {
                stopwatch.Stop();
                return new CheckResult(
                    Name: checkName,
                    Description: description,
                    Outcome: CheckOutcome.Incomplete,
                    Elapsed: stopwatch.Elapsed,
                    Command: baselineResult.Command,
                    Counts: null,
                    Summary: baselineResult.Error ?? "Could not collect clean Release VSTest TRX baseline for tests/Aion.Test.",
                    Details: baselineResult.Details,
                    SelectionReason: selectionReason);
            }

            baseline = baselineResult.Parsed;
        }

        var knownPatterns = request.KnownFailures ?? [];
        var (expectedTestNames, excludedKnownMethods, unexpectedBaselineFailures) =
            PrepareExpectedBaseline(baseline, knownPatterns);

        if (unexpectedBaselineFailures.Count > 0)
        {
            stopwatch.Stop();
            return new CheckResult(
                Name: checkName,
                Description: description,
                Outcome: CheckOutcome.Incomplete,
                Elapsed: stopwatch.Elapsed,
                Command: null,
                Counts: baseline.Counts,
                Summary: $"Clean Release tests/Aion.Test baseline has {unexpectedBaselineFailures.Count} unexpected failure(s); Mutato requires a clean passing baseline.",
                Details: unexpectedBaselineFailures.Take(15).ToArray(),
                SelectionReason: selectionReason);
        }

        if (expectedTestNames.Count == 0)
        {
            stopwatch.Stop();
            return new CheckResult(
                Name: checkName,
                Description: description,
                Outcome: CheckOutcome.Incomplete,
                Elapsed: stopwatch.Elapsed,
                Command: null,
                Counts: baseline.Counts,
                Summary: "Clean Release TRX baseline did not contain any verifiable test case identities.",
                Details: [],
                SelectionReason: selectionReason);
        }

        // 3. Prepare retained output directory and disposable isolated staging directory.
        var runId = $"{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..8]}";
        var outputDir = string.IsNullOrWhiteSpace(request.OutputDirectory)
            ? Path.Combine(repoRoot, "artifacts", "verify-mutation", runId)
            : Path.IsPathRooted(request.OutputDirectory)
                ? Path.GetFullPath(request.OutputDirectory)
                : Path.GetFullPath(Path.Combine(repoRoot, request.OutputDirectory));
        Directory.CreateDirectory(outputDir);

        var stdoutLogPath = Path.Combine(outputDir, "mutato-stdout.log");
        var stderrLogPath = Path.Combine(outputDir, "mutato-stderr.log");
        var jsonReportPath = Path.Combine(outputDir, "mutato-report.json");
        var htmlReportPath = Path.Combine(outputDir, "mutato-report.html");

        var stageDir = Path.Combine(repoRoot, "artifacts", "verify-mutation-stage", runId);
        var timeout = request.Timeout is { TotalMilliseconds: > 0 } customTimeout
            ? customTimeout
            : DefaultTimeout;

        try
        {
            StageIsolatedWorkspace(repoRoot, stageDir);

            var mutatoArgs = new List<string>
            {
                "tool",
                "run",
                "mutato",
                "--",
                "--project",
                CoreProductionProject,
                "--test-project",
                CoreTestProject,
                "-c",
                "Release",
                "--workers",
                _workers.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "--plain",
                "--no-history",
                "--no-precompile",
                "--files",
                string.Join(",", targetSelection.MutatoFileFilters),
                "--json",
                jsonReportPath,
                "--html",
                htmlReportPath
            };

            if (excludedKnownMethods.Count > 0)
            {
                mutatoArgs.Add("--exclude-test");
                mutatoArgs.Add(string.Join(",", excludedKnownMethods));
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(timeout);

            ProcessExecutionResult execution;
            try
            {
                execution = await _processRunner.RunAsync("dotnet", mutatoArgs, stageDir, timeoutCts.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                stopwatch.Stop();
                await File.WriteAllTextAsync(stdoutLogPath, $"Mutato invocation timed out after {timeout.TotalSeconds:F1}s.", CancellationToken.None);
                await File.WriteAllTextAsync(stderrLogPath, string.Empty, CancellationToken.None);

                var timeoutArtifacts = CollectExistingArtifacts(repoRoot, stdoutLogPath, stderrLogPath, jsonReportPath, htmlReportPath);
                var timeoutMetrics = new MutationMetrics(
                    Killed: 0,
                    Survived: 0,
                    Uncovered: 0,
                    Ignored: 0,
                    Invalid: 0,
                    CrashOnly: 0,
                    Timeout: 0,
                    Unverified: 0,
                    SelectedSites: targetSelection.MutatoFileFilters,
                    MissingOperators: targetSelection.MissingOperators,
                    ArtifactPaths: timeoutArtifacts,
                    Discovery: null);

                return new CheckResult(
                    Name: checkName,
                    Description: description,
                    Outcome: CheckOutcome.Incomplete,
                    Elapsed: stopwatch.Elapsed,
                    Command: new CommandRecord("dotnet", mutatoArgs, stageDir, -1, stopwatch.Elapsed),
                    Counts: null,
                    Summary: $"Mutato invocation timed out after {timeout.TotalSeconds:F1}s (budget: {timeout.TotalSeconds:F0}s, workers: {_workers}).",
                    Details: BuildDiagnosticDetails(targetSelection, ["Narrow the target with --target <path:start-end> or inspect retained logs."]),
                    SelectionReason: selectionReason,
                    Mutation: timeoutMetrics);
            }

            await File.WriteAllTextAsync(stdoutLogPath, execution.StdOut, cancellationToken);
            await File.WriteAllTextAsync(stderrLogPath, execution.StdErr, cancellationToken);
            var artifactPaths = CollectExistingArtifacts(repoRoot, stdoutLogPath, stderrLogPath, jsonReportPath, htmlReportPath);

            if (execution.Command.ExitCode != 0)
            {
                stopwatch.Stop();
                var metrics = new MutationMetrics(
                    0, 0, 0, 0, 0, 0, 0, 0,
                    targetSelection.MutatoFileFilters,
                    targetSelection.MissingOperators,
                    artifactPaths,
                    Discovery: null);

                return new CheckResult(
                    Name: checkName,
                    Description: description,
                    Outcome: CheckOutcome.Incomplete,
                    Elapsed: stopwatch.Elapsed,
                    Command: execution.Command,
                    Counts: null,
                    Summary: $"Mutato exited with code {execution.Command.ExitCode}; mutation results are incomplete.",
                    Details: BuildDiagnosticDetails(targetSelection, ExtractTailLines(execution)),
                    SelectionReason: selectionReason,
                    Mutation: metrics);
            }

            if (!File.Exists(jsonReportPath))
            {
                stopwatch.Stop();
                var combinedOut = $"{execution.StdOut}\n{execution.StdErr}";
                var noMutations = combinedOut.Contains("No mutations found", StringComparison.OrdinalIgnoreCase);
                var summary = noMutations
                    ? "Mutato found 0 mutation sites for the selected Core target(s) and wrote no JSON report; coverage of changed behavior is unverified."
                    : "Mutato exited 0 but did not produce the expected JSON report.";

                var metrics = new MutationMetrics(
                    0, 0, 0, 0, 0, 0, 0, 0,
                    targetSelection.MutatoFileFilters,
                    targetSelection.MissingOperators,
                    artifactPaths,
                    Discovery: null);

                return new CheckResult(
                    Name: checkName,
                    Description: description,
                    Outcome: CheckOutcome.Incomplete,
                    Elapsed: stopwatch.Elapsed,
                    Command: execution.Command,
                    Counts: null,
                    Summary: summary,
                    Details: BuildDiagnosticDetails(targetSelection, ExtractTailLines(execution)),
                    SelectionReason: selectionReason,
                    Mutation: metrics);
            }

            MutatoParsedReport parsedReport;
            try
            {
                parsedReport = MutatoReportParser.ParseFile(jsonReportPath, stageDir);
            }
            catch (FormatException ex)
            {
                stopwatch.Stop();
                var metrics = new MutationMetrics(
                    0, 0, 0, 0, 0, 0, 0, 0,
                    targetSelection.MutatoFileFilters,
                    targetSelection.MissingOperators,
                    artifactPaths,
                    Discovery: null);

                return new CheckResult(
                    Name: checkName,
                    Description: description,
                    Outcome: CheckOutcome.Incomplete,
                    Elapsed: stopwatch.Elapsed,
                    Command: execution.Command,
                    Counts: null,
                    Summary: $"Mutato JSON report could not be parsed: {ex.Message}",
                    Details: BuildDiagnosticDetails(targetSelection, []),
                    SelectionReason: selectionReason,
                    Mutation: metrics);
            }

            var discovery = CompareDiscovery(
                baseline.TestNames?.Count ?? baseline.Counts.Discovered,
                expectedTestNames,
                parsedReport.TestIdentities,
                excludedKnownMethods);
            var selectedSites = parsedReport.SelectedSites.Count > 0
                ? parsedReport.SelectedSites
                : targetSelection.MutatoFileFilters;

            var finalMetrics = new MutationMetrics(
                Killed: parsedReport.Killed,
                Survived: parsedReport.Survived,
                Uncovered: parsedReport.Uncovered,
                Ignored: parsedReport.Ignored,
                Invalid: parsedReport.Invalid,
                CrashOnly: parsedReport.CrashOnly,
                Timeout: parsedReport.Timeout,
                Unverified: parsedReport.Unverified,
                SelectedSites: selectedSites,
                MissingOperators: targetSelection.MissingOperators,
                ArtifactPaths: artifactPaths,
                Discovery: discovery);

            stopwatch.Stop();
            return BuildEvaluatedResult(
                checkName,
                description,
                selectionReason,
                execution.Command,
                stopwatch.Elapsed,
                targetSelection,
                parsedReport,
                finalMetrics,
                discovery);
        }
        finally
        {
            TryDeleteDirectory(stageDir);
        }
    }

    private static CheckResult BuildEvaluatedResult(
        string checkName,
        string description,
        string selectionReason,
        CommandRecord command,
        TimeSpan elapsed,
        MutatoTargetSelection targetSelection,
        MutatoParsedReport parsedReport,
        MutationMetrics metrics,
        MutationDiscoveryComparison discovery)
    {
        var details = new List<string>();
        foreach (var note in targetSelection.FollowedFromWrappers)
            details.Add(note);

        if (!discovery.Matched)
        {
            if (discovery.MissingIdentities.Count > 0)
            {
                details.Add($"Missing from Mutato ({discovery.MissingIdentities.Count}): {string.Join(", ", discovery.MissingIdentities.Take(5))}");
            }

            if (discovery.ExtraIdentities.Count > 0)
            {
                details.Add($"Unexpected in Mutato ({discovery.ExtraIdentities.Count}): {string.Join(", ", discovery.ExtraIdentities.Take(5))}");
            }

            return new CheckResult(
                Name: checkName,
                Description: description,
                Outcome: CheckOutcome.Incomplete,
                Elapsed: elapsed,
                Command: command,
                Counts: null,
                Summary: $"Mutato test discovery/identity mismatch against clean Release TRX ({discovery.MutatoDiscovered} Mutato vs {discovery.ExpectedMutatoDiscovered} expected from {discovery.CleanDiscovered} clean Release).",
                Details: details,
                SelectionReason: selectionReason,
                Mutation: metrics);
        }

        if (parsedReport.Total == 0)
        {
            return new CheckResult(
                Name: checkName,
                Description: description,
                Outcome: CheckOutcome.Incomplete,
                Elapsed: elapsed,
                Command: command,
                Counts: null,
                Summary: "Mutato report contained 0 mutation sites for the selected Core target(s).",
                Details: details,
                SelectionReason: selectionReason,
                Mutation: metrics);
        }

        if (parsedReport.Unverified > 0 || parsedReport.Timeout > 0)
        {
            details.Add($"Unverified={parsedReport.Unverified}, Timeout={parsedReport.Timeout} require investigation before treating mutation evidence as complete.");
            foreach (var survivor in parsedReport.Survivors.Take(10))
                details.Add($"Survivor: {survivor}");

            return new CheckResult(
                Name: checkName,
                Description: description,
                Outcome: CheckOutcome.Incomplete,
                Elapsed: elapsed,
                Command: command,
                Counts: null,
                Summary: $"Mutato check incomplete: {parsedReport.Timeout} timeout(s), {parsedReport.Unverified} unverified ({parsedReport.Killed} killed, {parsedReport.Survived} survived, {parsedReport.Uncovered} uncovered).",
                Details: details,
                SelectionReason: selectionReason,
                Mutation: metrics);
        }

        if (parsedReport.Survived > 0 || parsedReport.Uncovered > 0 || parsedReport.CrashOnly > 0)
        {
            foreach (var survivor in parsedReport.Survivors.Take(10))
                details.Add($"Survivor: {survivor}");
            foreach (var uncovered in parsedReport.UncoveredFindings.Take(5))
                details.Add($"Uncovered: {uncovered}");
            foreach (var crash in parsedReport.CrashOnlyFindings.Take(5))
                details.Add($"Crash-only: {crash}");

            return new CheckResult(
                Name: checkName,
                Description: description,
                Outcome: CheckOutcome.Review,
                Elapsed: elapsed,
                Command: command,
                Counts: null,
                Summary: $"Mutato advisory review: {parsedReport.Killed} killed, {parsedReport.Survived} survived, {parsedReport.Uncovered} uncovered, {parsedReport.CrashOnly} crash-only ({discovery.MutatoDiscovered}/{discovery.ExpectedMutatoDiscovered} test identities verified).",
                Details: details,
                SelectionReason: selectionReason,
                Mutation: metrics);
        }

        return new CheckResult(
            Name: checkName,
            Description: description,
            Outcome: CheckOutcome.Pass,
            Elapsed: elapsed,
            Command: command,
            Counts: null,
            Summary: $"Mutato killed {parsedReport.Killed} of {parsedReport.Total} Core mutation(s) with 0 survivors ({discovery.MutatoDiscovered}/{discovery.ExpectedMutatoDiscovered} test identities verified).",
            Details: details,
            SelectionReason: selectionReason,
            Mutation: metrics);
    }

    private async Task<(bool Available, CommandRecord? Command, string Summary, IReadOnlyList<string> Details)> VerifyMutatoAvailableAsync(
        string repoRoot,
        CancellationToken cancellationToken)
    {
        var manifestPath = Path.Combine(repoRoot, ".config", "dotnet-tools.json");
        if (!File.Exists(manifestPath))
        {
            return (false, null, "Local tool manifest .config/dotnet-tools.json is missing; Mutato 0.9.15 is unavailable.", ["Restore or create .config/dotnet-tools.json pinning mutato 0.9.15."]);
        }

        var execution = await _processRunner.RunAsync(
            "dotnet",
            ["tool", "run", "mutato", "--version"],
            repoRoot,
            cancellationToken);

        if (execution.Command.ExitCode == 0)
            return (true, execution.Command, string.Empty, []);

        return (
            false,
            execution.Command,
            "Pinned local tool 'mutato' (0.9.15) is not restored or unavailable. Run 'dotnet tool restore'.",
            ExtractTailLines(execution));
    }

    private async Task<(TrxParseResult? Parsed, CommandRecord? Command, string? Error, IReadOnlyList<string> Details)> CollectCleanReleaseBaselineAsync(
        string repoRoot,
        CancellationToken cancellationToken)
    {
        var runId = Guid.NewGuid().ToString("N");
        var trxRelDir = $"TestResults/aion-verify-mutato-baseline/{runId}";
        var trxFullDir = Path.Combine(repoRoot, "TestResults", "aion-verify-mutato-baseline", runId);
        Directory.CreateDirectory(trxFullDir);

        try
        {
            const string trxFileName = "baseline.trx";
            var execution = await _processRunner.RunAsync(
                "dotnet",
                [
                    "test",
                    CoreTestProject,
                    "-m:1",
                    "-c",
                    "Release",
                    "--logger",
                    $"trx;LogFileName={trxFileName}",
                    "--results-directory",
                    trxRelDir,
                    "--",
                    "RunConfiguration.TreatNoTestsAsError=true"
                ],
                repoRoot,
                cancellationToken);

            var trxPath = Path.Combine(trxFullDir, trxFileName);
            if (!File.Exists(trxPath))
            {
                trxPath = Directory.EnumerateFiles(trxFullDir, "*.trx", SearchOption.AllDirectories)
                    .FirstOrDefault() ?? string.Empty;
            }

            if (string.IsNullOrEmpty(trxPath) || !File.Exists(trxPath))
            {
                return (
                    null,
                    execution.Command,
                    $"Clean Release baseline VSTest run did not produce a TRX report (exit code {execution.Command.ExitCode}).",
                    ExtractTailLines(execution));
            }

            try
            {
                return (TrxReportParser.ParseFile(trxPath), execution.Command, null, []);
            }
            catch (FormatException ex)
            {
                return (null, execution.Command, $"Clean Release baseline TRX could not be parsed: {ex.Message}", []);
            }
        }
        finally
        {
            TryDeleteDirectory(trxFullDir);
        }
    }

    private static (
        IReadOnlyList<string> ExpectedTestNames,
        IReadOnlyList<string> ExcludedKnownMethods,
        IReadOnlyList<string> UnexpectedFailures) PrepareExpectedBaseline(
            TrxParseResult baseline,
            IReadOnlyList<string> knownFailurePatterns)
    {
        var unexpectedFailures = new List<string>();
        var excludedMethods = new HashSet<string>(StringComparer.Ordinal);

        var failedEntries = baseline.FailedTestEntries ?? [];
        if (failedEntries.Count > 0)
        {
            foreach (var entry in failedEntries)
            {
                var isKnown = knownFailurePatterns.Any(pattern =>
                    entry.TestName.Contains(pattern, StringComparison.OrdinalIgnoreCase));
                if (isKnown)
                    excludedMethods.Add(ExtractMethodName(entry.TestName));
                else
                    unexpectedFailures.Add(entry.DisplayText);
            }
        }
        else if (baseline.FailedTests.Count > 0)
        {
            foreach (var failed in baseline.FailedTests)
            {
                var isKnown = knownFailurePatterns.Any(pattern =>
                    failed.Contains(pattern, StringComparison.OrdinalIgnoreCase));
                if (isKnown)
                    excludedMethods.Add(ExtractMethodName(failed));
                else
                    unexpectedFailures.Add(failed);
            }
        }

        var allNames = baseline.TestNames ?? [];
        var expected = allNames
            .Where(name => !excludedMethods.Contains(ExtractMethodName(name)))
            .ToArray();

        return (
            expected,
            excludedMethods.OrderBy(m => m, StringComparer.Ordinal).ToArray(),
            unexpectedFailures);
    }

    private static MutationDiscoveryComparison CompareDiscovery(
        int cleanTotalDiscovered,
        IReadOnlyList<string> cleanExpectedNames,
        IReadOnlyList<string> mutatoDiscoveredNames,
        IReadOnlyList<string> excludedKnownMethods)
    {
        var expectedSet = new HashSet<string>(cleanExpectedNames, StringComparer.Ordinal);
        var mutatoSet = new HashSet<string>(mutatoDiscoveredNames, StringComparer.Ordinal);

        var missingIdentities = expectedSet
            .Where(name => !mutatoSet.Contains(name))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        var extraIdentities = mutatoSet
            .Where(name => !expectedSet.Contains(name))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        var matched =
            cleanExpectedNames.Count > 0 &&
            cleanExpectedNames.Count == mutatoDiscoveredNames.Count &&
            missingIdentities.Length == 0 &&
            extraIdentities.Length == 0;

        return new MutationDiscoveryComparison(
            CleanDiscovered: cleanTotalDiscovered,
            ExpectedMutatoDiscovered: cleanExpectedNames.Count,
            MutatoDiscovered: mutatoDiscoveredNames.Count,
            ExcludedKnownFailureMethods: excludedKnownMethods,
            MissingIdentities: missingIdentities.Take(20).ToArray(),
            ExtraIdentities: extraIdentities.Take(20).ToArray(),
            Matched: matched);
    }

    private static string ExtractMethodName(string displayName)
    {
        var parenIndex = displayName.IndexOf('(');
        var trimmed = parenIndex >= 0 ? displayName[..parenIndex] : displayName;
        var sepIndex = trimmed.IndexOf(" — ", StringComparison.Ordinal);
        return (sepIndex >= 0 ? trimmed[..sepIndex] : trimmed).Trim();
    }

    private static IReadOnlyList<string> BuildCandidatePaths(MutationCheckRequest request)
    {
        if (request.ExplicitTargets.Count > 0)
            return request.ExplicitTargets.Concat(request.ChangedProductionFiles).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        return request.ChangedProductionFiles;
    }

    private static string BuildSelectionReason(MutationCheckRequest request, MutatoTargetSelection selection)
    {
        if (request.IsAdvisoryFullMode)
        {
            return selection.MutatoFileFilters.Count == 0
                ? "Advisory full-mode Mutato check: no Core diff or --target specified."
                : $"Advisory full-mode Mutato check on Core targets: {string.Join(", ", selection.MutatoFileFilters)}.";
        }

        if (request.ExplicitTargets.Count > 0)
            return $"Explicit production target(s) specified for isolated Mutato verification: {string.Join(", ", request.ExplicitTargets)}.";

        if (selection.MutatoFileFilters.Count > 0)
            return $"Core production code changed; isolated Mutato verification selected: {string.Join(", ", selection.MutatoFileFilters)}.";

        return "No Core C# targets in scope for Mutato.";
    }

    private static void StageIsolatedWorkspace(string repoRoot, string stageDir)
    {
        Directory.CreateDirectory(stageDir);

        foreach (var file in StagedRootFiles)
        {
            var source = Path.Combine(repoRoot, file);
            if (File.Exists(source))
                File.Copy(source, Path.Combine(stageDir, file), overwrite: true);
        }

        foreach (var relDir in StagedDirectories)
        {
            var sourceDir = Path.Combine(repoRoot, relDir.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(sourceDir))
                continue;

            var destDir = Path.Combine(stageDir, relDir.Replace('/', Path.DirectorySeparatorChar));
            CopyDirectoryFiltered(sourceDir, destDir);
        }
    }

    private static void CopyDirectoryFiltered(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);

        foreach (var filePath in Directory.EnumerateFiles(sourceDir))
        {
            var fileName = Path.GetFileName(filePath);
            File.Copy(filePath, Path.Combine(destDir, fileName), overwrite: true);
        }

        foreach (var subDir in Directory.EnumerateDirectories(sourceDir))
        {
            var dirName = Path.GetFileName(subDir);
            if (ExcludedDirectoryNames.Contains(dirName))
                continue;

            CopyDirectoryFiltered(subDir, Path.Combine(destDir, dirName));
        }
    }

    private static IReadOnlyList<string> CollectExistingArtifacts(string repoRoot, params string[] candidatePaths)
    {
        var results = new List<string>();
        var normalizedRoot = Path.GetFullPath(repoRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

        foreach (var path in candidatePaths)
        {
            if (!File.Exists(path))
                continue;

            var full = Path.GetFullPath(path);
            if (full.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
                results.Add(full[normalizedRoot.Length..].Replace('\\', '/'));
            else
                results.Add(full);
        }

        return results;
    }

    private static IReadOnlyList<string> BuildDiagnosticDetails(
        MutatoTargetSelection selection,
        IReadOnlyList<string> tailLines)
    {
        var details = new List<string>();
        details.AddRange(selection.FollowedFromWrappers);
        details.AddRange(tailLines);
        return details;
    }

    private static IReadOnlyList<string> ExtractTailLines(ProcessExecutionResult execution) =>
        $"{execution.StdOut}\n{execution.StdErr}"
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)
            .TakeLast(15)
            .ToArray();

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Best-effort cleanup of disposable staging directory.
        }
    }
}

public sealed class CompositeMutationCheckProvider(
    MutatoCheckRunner mutatoRunner,
    StrykerArithmeticCheckRunner? strykerRunner = null) : IMutationCheckProvider
{
    private readonly MutatoCheckRunner _mutatoRunner = mutatoRunner ?? throw new ArgumentNullException(nameof(mutatoRunner));
    private readonly StrykerArithmeticCheckRunner? _strykerRunner = strykerRunner;

    public async Task<IReadOnlyList<CheckResult>> RunAsync(
        MutationCheckRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var isFullMode = request.IsAdvisoryFullMode || request.IsFullMode;
        var hasAnyScope = request.CoreChanged ||
            request.ChangedProductionFiles.Count > 0 ||
            request.ExplicitTargets.Count > 0 ||
            request.TestOnlyChanges;

        if (!hasAnyScope && !isFullMode)
            return [];

        var checks = new List<CheckResult>
        {
            await _mutatoRunner.RunMutatoAsync(request, cancellationToken)
        };

        if (_strykerRunner is not null)
        {
            if (isFullMode)
            {
                if (!request.BuildPassed)
                {
                    checks.Add(new CheckResult(
                        Name: "mutation:stryker",
                        Description: "Advisory Stryker.NET 5.2.0 generic arithmetic cross-check",
                        Outcome: CheckOutcome.Skipped,
                        Elapsed: TimeSpan.Zero,
                        Command: null,
                        Counts: null,
                        Summary: "Skipped advisory Stryker.NET cross-check because solution build failed.",
                        Details: [],
                        SelectionReason: "Full mode advisory generic arithmetic cross-check."));
                }
                else
                {
                    checks.Add(await _strykerRunner.RunAsync(
                        new StrykerArithmeticRequest(
                            RepositoryRoot: request.RepositoryRoot,
                            CandidatePaths: [],
                            IncludeAllOperators: true,
                            SelectionReason: "Full mode advisory generic arithmetic cross-check across all NumericSpanOperations operators.",
                            OutputDirectory: string.IsNullOrWhiteSpace(request.OutputDirectory) ? null : Path.Combine(request.OutputDirectory, "stryker"),
                            Timeout: request.Timeout),
                        cancellationToken));
                }
            }
            else if (request.GenericArithmeticChanged)
            {
                if (!request.BuildPassed)
                {
                    checks.Add(new CheckResult(
                        Name: "mutation:stryker",
                        Description: "Advisory Stryker.NET 5.2.0 generic arithmetic cross-check",
                        Outcome: CheckOutcome.Skipped,
                        Elapsed: TimeSpan.Zero,
                        Command: null,
                        Counts: null,
                        Summary: "Skipped advisory Stryker.NET cross-check because solution build failed.",
                        Details: [],
                        SelectionReason: "Generic arithmetic operator or delegating wrapper changed."));
                }
                else
                {
                    var candidatePaths = request.ExplicitTargets.Count > 0
                        ? request.ExplicitTargets
                        : request.ChangedProductionFiles;
                    var reason = request.ExplicitTargets.Count > 0
                        ? $"Explicit target(s) matched generic arithmetic scope: {string.Join(", ", request.ExplicitTargets)}."
                        : "Generic arithmetic operator or delegating wrapper changed; running isolated Stryker.NET 5.2.0 cross-check.";

                    checks.Add(await _strykerRunner.RunAsync(
                        new StrykerArithmeticRequest(
                            RepositoryRoot: request.RepositoryRoot,
                            CandidatePaths: candidatePaths,
                            IncludeAllOperators: false,
                            SelectionReason: reason,
                            OutputDirectory: string.IsNullOrWhiteSpace(request.OutputDirectory) ? null : Path.Combine(request.OutputDirectory, "stryker"),
                            Timeout: request.Timeout),
                        cancellationToken));
                }
            }
        }
        else if (request.GenericArithmeticChanged)
        {
            checks.Add(new CheckResult(
                Name: "mutation:stryker",
                Description: "Scoped Stryker.NET 5.2.0 fallback mutation check (pending #177)",
                Outcome: CheckOutcome.NotRun,
                Elapsed: TimeSpan.Zero,
                Command: null,
                Counts: null,
                Summary: "Pending Stryker.NET 5.2.0 fallback integration (#177); generic-arithmetic/formula mutation survivors were not evaluated.",
                Details: ["Tracked in #177; plug in via IMutationCheckProvider."],
                SelectionReason: "Generic arithmetic, aggregation, or formula code changed where Stryker.NET fallback applies."));
        }

        return checks;
    }
}
