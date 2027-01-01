using System.Diagnostics;
using Aion.Verify.Execution;
using Aion.Verify.Models;

namespace Aion.Verify.Mutation;

public sealed record StrykerArithmeticRequest(
    string RepositoryRoot,
    IReadOnlyList<string> CandidatePaths,
    bool IncludeAllOperators,
    string SelectionReason,
    string? OutputDirectory = null,
    TimeSpan? Timeout = null);

/// <summary>
/// Isolated Stryker.NET 5.2.0 generic arithmetic cross-check runner.
/// Copies only the minimal project graph into a disposable workspace under <c>artifacts/stryker/</c>
/// so ordinary repository <c>bin/</c>, <c>obj/</c>, and NuGet outputs are never modified,
/// dynamically computes character-offset spans for the current file text, reconciles test discovery
/// against a clean Release VSTest TRX run (including xUnit <c>[Theory]</c> row multiplicity), and
/// reports compile-error separation and console-vs-JSON discrepancies without score thresholds.
/// </summary>
public sealed class StrykerArithmeticCheckRunner(
    IProcessRunner processRunner,
    TimeSpan? invocationTimeout = null,
    int maxConcurrency = 2)
{
    public const string ToolName = "Stryker.NET";
    public const string ToolVersion = "5.2.0";
    public static readonly TimeSpan DefaultInvocationTimeout = TimeSpan.FromSeconds(180);

    private readonly IProcessRunner _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));
    private readonly TimeSpan _invocationTimeout = invocationTimeout ?? DefaultInvocationTimeout;
    private readonly int _maxConcurrency = Math.Clamp(maxConcurrency, 1, 2);

    public async Task<CheckResult> RunAsync(
        StrykerArithmeticRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var stopwatch = Stopwatch.StartNew();
        var repoRoot = Path.GetFullPath(request.RepositoryRoot);

        // 1. Dynamically resolve arithmetic operator spans & delegating wrappers from current file text.
        StrykerArithmeticScope scope;
        try
        {
            scope = StrykerSpanResolver.Resolve(repoRoot, request.CandidatePaths, request.IncludeAllOperators);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            stopwatch.Stop();
            return new CheckResult(
                Name: "mutation:stryker",
                Description: "Advisory Stryker.NET 5.2.0 generic arithmetic cross-check",
                Outcome: CheckOutcome.Incomplete,
                Elapsed: stopwatch.Elapsed,
                Command: null,
                Counts: null,
                Summary: $"Failed to resolve generic arithmetic spans: {ex.Message}",
                Details: [ex.Message],
                SelectionReason: request.SelectionReason);
        }

        if (scope.ResolutionErrors.Count > 0)
        {
            stopwatch.Stop();
            return new CheckResult(
                Name: "mutation:stryker",
                Description: "Advisory Stryker.NET 5.2.0 generic arithmetic cross-check",
                Outcome: CheckOutcome.Incomplete,
                Elapsed: stopwatch.Elapsed,
                Command: null,
                Counts: null,
                Summary: $"Failed to resolve generic arithmetic spans: {string.Join("; ", scope.ResolutionErrors)}",
                Details: scope.ResolutionErrors,
                SelectionReason: request.SelectionReason);
        }

        if (scope.IsEmpty)
        {
            stopwatch.Stop();
            return new CheckResult(
                Name: "mutation:stryker",
                Description: "Advisory Stryker.NET 5.2.0 generic arithmetic cross-check",
                Outcome: CheckOutcome.NotRun,
                Elapsed: stopwatch.Elapsed,
                Command: null,
                Counts: null,
                Summary: "Empty generic arithmetic scope; no arithmetic operators or delegating wrappers matched.",
                Details: ["No generic arithmetic operators or delegating wrappers matched the candidate paths."],
                SelectionReason: request.SelectionReason);
        }

        // 2. Verify local pinned dotnet-stryker 5.2.0 tool is restored and runnable.
        var probeResult = await ProbeStrykerToolAsync(repoRoot, cancellationToken);
        if (probeResult is not null)
        {
            stopwatch.Stop();
            return probeResult with { Elapsed = stopwatch.Elapsed, SelectionReason = request.SelectionReason };
        }

        // 3. Provision disposable workspace and retained artifact directory.
        var runId = $"{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..8]}";
        var artifactRoot = string.IsNullOrWhiteSpace(request.OutputDirectory)
            ? Path.Combine(repoRoot, "artifacts", "stryker", runId)
            : Path.IsPathRooted(request.OutputDirectory)
                ? Path.GetFullPath(request.OutputDirectory)
                : Path.GetFullPath(Path.Combine(repoRoot, request.OutputDirectory));
        var workspaceDir = Path.Combine(repoRoot, "artifacts", "verify-mutation-stage", $"stryker-{runId}");
        var outputDir = Path.Combine(artifactRoot, "output");
        var logsDir = Path.Combine(artifactRoot, "logs");
        var trxDir = Path.Combine(logsDir, "trx");
        var consoleLogPath = Path.Combine(logsDir, "stryker-console.log");
        var effectiveTimeout = request.Timeout is { TotalMilliseconds: > 0 } customTimeout
            ? customTimeout
            : _invocationTimeout;

        Directory.CreateDirectory(workspaceDir);
        Directory.CreateDirectory(outputDir);
        Directory.CreateDirectory(trxDir);

        var siteRecords = scope.Sites
            .Select(s => new MutationSiteRecord(
                FilePath: $"src/Aion/{s.FilePath}",
                Symbol: s.OperatorName,
                StartOffset: s.StartOffset,
                EndOffset: s.EndOffset,
                StartLine: s.StartLine,
                EndLine: s.EndLine,
                MutateArgument: s.MutateArgument))
            .ToArray();

        try
        {
            IsolatedWorkspaceStager.StageCoreWorkspace(repoRoot, workspaceDir);

            var isolatedTestDir = Path.Combine(workspaceDir, "tests", "Aion.Test");

            // 4. Run Stryker.NET 5.2.0 first on the pristine isolated workspace so Buildalyzer's
            // simulated build succeeds and populates testFiles for per-method discovery reconciliation.
            var strykerArgs = BuildStrykerArguments(scope.Sites, outputDir, _maxConcurrency);
            ProcessExecutionResult strykerExec;
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(effectiveTimeout);

            try
            {
                strykerExec = await _processRunner.RunAsync("dotnet", strykerArgs, isolatedTestDir, timeoutCts.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                stopwatch.Stop();
                await File.WriteAllTextAsync(
                    consoleLogPath,
                    $"Stryker.NET timed out after {effectiveTimeout.TotalSeconds:0.#}s.\n",
                    CancellationToken.None);

                var timeoutArtifacts = new MutationArtifactPaths(
                    OutputDirectory: outputDir,
                    ConsoleLogPath: consoleLogPath,
                    JsonReportPath: null,
                    HtmlReportPath: null,
                    BaselineTrxPath: null);

                return new CheckResult(
                    Name: "mutation:stryker",
                    Description: "Advisory Stryker.NET 5.2.0 generic arithmetic cross-check",
                    Outcome: CheckOutcome.Incomplete,
                    Elapsed: stopwatch.Elapsed,
                    Command: new CommandRecord("dotnet", strykerArgs, isolatedTestDir, -1, stopwatch.Elapsed),
                    Counts: null,
                    Summary: $"Stryker.NET generic arithmetic cross-check timed out after {effectiveTimeout.TotalSeconds:0.#}s.",
                    Details:
                    [
                        $"Timeout ceiling: {effectiveTimeout.TotalSeconds:0.#}s, concurrency: {_maxConcurrency}.",
                        $"Artifacts retained under {artifactRoot}."
                    ],
                    SelectionReason: request.SelectionReason,
                    StrykerMutation: new MutationCheckData(
                        Tool: ToolName,
                        ToolVersion: ToolVersion,
                        Advisory: true,
                        Counts: new MutationCounts(0, 0, 0, 0, 0, 0, 0, null, 0),
                        SelectedSites: siteRecords,
                        ResolvedWrappers: scope.ResolvedWrappers,
                        Survivors: [],
                        Uncovered: [],
                        MissedOperators: [],
                        Discovery: null,
                        Artifacts: timeoutArtifacts));
            }

            var combinedConsole = string.IsNullOrWhiteSpace(strykerExec.StdErr)
                ? strykerExec.StdOut
                : $"{strykerExec.StdOut}\n--- STDERR ---\n{strykerExec.StdErr}";
            await File.WriteAllTextAsync(consoleLogPath, combinedConsole, cancellationToken);

            var jsonReportPath = Path.Combine(outputDir, "reports", "mutation-report.json");
            var htmlReportPath = Path.Combine(outputDir, "reports", "mutation-report.html");
            var hasJsonReport = File.Exists(jsonReportPath);
            var hasHtmlReport = File.Exists(htmlReportPath);

            if (!hasJsonReport)
            {
                var missingReportArtifacts = new MutationArtifactPaths(
                    OutputDirectory: outputDir,
                    ConsoleLogPath: consoleLogPath,
                    JsonReportPath: null,
                    HtmlReportPath: hasHtmlReport ? htmlReportPath : null,
                    BaselineTrxPath: null);

                stopwatch.Stop();
                return new CheckResult(
                    Name: "mutation:stryker",
                    Description: "Advisory Stryker.NET 5.2.0 generic arithmetic cross-check",
                    Outcome: CheckOutcome.Incomplete,
                    Elapsed: stopwatch.Elapsed,
                    Command: strykerExec.Command,
                    Counts: null,
                    Summary: $"Stryker.NET did not produce mutation-report.json (exit code {strykerExec.Command.ExitCode}).",
                    Details:
                    [
                        $"Console log: {consoleLogPath}",
                        $"Expected report: {jsonReportPath}"
                    ],
                    SelectionReason: request.SelectionReason,
                    StrykerMutation: new MutationCheckData(
                        Tool: ToolName,
                        ToolVersion: ToolVersion,
                        Advisory: true,
                        Counts: new MutationCounts(0, 0, 0, 0, 0, 0, 0, null, 0),
                        SelectedSites: siteRecords,
                        ResolvedWrappers: scope.ResolvedWrappers,
                        Survivors: [],
                        Uncovered: [],
                        MissedOperators: [],
                        Discovery: null,
                        Artifacts: missingReportArtifacts));
            }

            // 5. Clean Stryker build outputs inside the isolated workspace and collect a clean
            // Release VSTest TRX baseline for exact discovery and [Theory] row-multiplicity reconciliation.
            IsolatedWorkspaceStager.CleanBuildOutputs(workspaceDir);

            var trxArgs = new[]
            {
                "test", "Aion.Test.csproj",
                "-c", "Release",
                "-m:1",
                "--logger", "trx",
                "--results-directory", trxDir
            };

            var baselineResult = await _processRunner.RunAsync("dotnet", trxArgs, isolatedTestDir, cancellationToken);
            var baselineTrxPath = Directory.Exists(trxDir)
                ? Directory.GetFiles(trxDir, "*.trx").OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()
                : null;
            TrxDiscoverySummary? baselineDiscovery = baselineTrxPath is not null
                ? TrxReportParser.ParseDiscoveryFile(baselineTrxPath)
                : null;

            var artifacts = new MutationArtifactPaths(
                OutputDirectory: outputDir,
                ConsoleLogPath: consoleLogPath,
                JsonReportPath: jsonReportPath,
                HtmlReportPath: hasHtmlReport ? htmlReportPath : null,
                BaselineTrxPath: baselineTrxPath);

            // 6. Parse JSON + console reports and reconcile discovery against baseline TRX.
            var jsonContent = await File.ReadAllTextAsync(jsonReportPath, cancellationToken);
            var parsed = StrykerReportParser.Parse(jsonContent, combinedConsole, scope);

            MutationDiscoveryRecord discovery;
            if (baselineDiscovery is null)
            {
                discovery = new MutationDiscoveryRecord(
                    IsMatch: false,
                    BaselineDiscovered: 0,
                    ToolConsoleDiscovered: parsed.ConsoleDiscoveredTests,
                    ToolJsonDiscovered: parsed.JsonDiscoveredTests,
                    TheoryMethodsReconciled: 0,
                    Mismatches: [$"Baseline Release VSTest TRX was not produced (dotnet test exit code {baselineResult.Command.ExitCode})."]);
            }
            else
            {
                discovery = StrykerReportParser.ReconcileDiscovery(baselineDiscovery, parsed);
            }

            var counts = new MutationCounts(
                Killed: parsed.Killed,
                Survived: parsed.Survived,
                NoCoverage: parsed.NoCoverage,
                Ignored: parsed.IgnoredInScope,
                Timeout: parsed.Timeout,
                CompileErrorInScope: parsed.CompileErrorInScope,
                CompileErrorProjectWideJson: parsed.CompileErrorProjectWideJson,
                CompileErrorProjectWideConsole: parsed.CompileErrorProjectWideConsole,
                ConsoleVsJsonCompileErrorDiscrepancy: parsed.ConsoleVsJsonCompileErrorDiscrepancy);

            var mutationData = new MutationCheckData(
                Tool: ToolName,
                ToolVersion: ToolVersion,
                Advisory: true,
                Counts: counts,
                SelectedSites: siteRecords,
                ResolvedWrappers: scope.ResolvedWrappers,
                Survivors: parsed.Survivors,
                Uncovered: parsed.Uncovered,
                MissedOperators: parsed.MissedOperators,
                Discovery: discovery,
                Artifacts: artifacts);

            var (outcome, summary, details) = EvaluateOutcome(parsed, counts, discovery, scope, artifacts);
            stopwatch.Stop();

            return new CheckResult(
                Name: "mutation:stryker",
                Description: "Advisory Stryker.NET 5.2.0 generic arithmetic cross-check",
                Outcome: outcome,
                Elapsed: stopwatch.Elapsed,
                Command: strykerExec.Command,
                Counts: null,
                Summary: summary,
                Details: details,
                SelectionReason: request.SelectionReason,
                StrykerMutation: mutationData);
        }
        finally
        {
            IsolatedWorkspaceStager.TryDeleteDirectory(workspaceDir);
        }
    }

    private async Task<CheckResult?> ProbeStrykerToolAsync(
        string repoRoot,
        CancellationToken cancellationToken)
    {
        try
        {
            var probe = await _processRunner.RunAsync(
                "dotnet",
                ["tool", "run", "dotnet-stryker", "--", "--help"],
                repoRoot,
                cancellationToken);

            if (probe.Command.ExitCode == 0)
                return null;

            return new CheckResult(
                Name: "mutation:stryker",
                Description: "Advisory Stryker.NET 5.2.0 generic arithmetic cross-check",
                Outcome: CheckOutcome.Blocked,
                Elapsed: probe.Command.Elapsed,
                Command: probe.Command,
                Counts: null,
                Summary: "Pinned dotnet-stryker 5.2.0 local tool is not restored or unavailable. Run 'dotnet tool restore' first.",
                Details: BuildProbeDetails(probe));
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            return new CheckResult(
                Name: "mutation:stryker",
                Description: "Advisory Stryker.NET 5.2.0 generic arithmetic cross-check",
                Outcome: CheckOutcome.Blocked,
                Elapsed: TimeSpan.Zero,
                Command: null,
                Counts: null,
                Summary: $"Unable to invoke dotnet-stryker 5.2.0: {ex.Message}. Run 'dotnet tool restore' and verify dotnet is on PATH.",
                Details: [ex.Message]);
        }
    }

    private static string[] BuildStrykerArguments(
        IReadOnlyList<StrykerOperatorSite> sites,
        string outputDir,
        int concurrency)
    {
        var args = new List<string>
        {
            "tool", "run", "dotnet-stryker", "--",
            "--skip-version-check",
            "--configuration", "Release",
            "--concurrency", concurrency.ToString(),
            "--project", "Aion.csproj",
            "--test-project", "Aion.Test.csproj"
        };

        foreach (var site in sites)
        {
            args.Add("--mutate");
            args.Add(site.MutateArgument);
        }

        args.Add("--reporter");
        args.Add("Json");
        args.Add("--reporter");
        args.Add("Html");
        args.Add("--reporter");
        args.Add("ClearText");
        args.Add("--output");
        args.Add(outputDir);

        return [.. args];
    }

    private static (CheckOutcome Outcome, string Summary, IReadOnlyList<string> Details) EvaluateOutcome(
        StrykerParsedReport parsed,
        MutationCounts counts,
        MutationDiscoveryRecord discovery,
        StrykerArithmeticScope scope,
        MutationArtifactPaths artifacts)
    {
        var totalInScope = counts.Killed + counts.Survived + counts.NoCoverage + counts.Timeout + counts.CompileErrorInScope + parsed.RuntimeError;
        var details = new List<string>
        {
            $"Selected {scope.Sites.Count} generic arithmetic operator site(s): {string.Join(", ", scope.Sites.Select(s => s.OperatorName))}.",
            $"Compile errors: in-scope={counts.CompileErrorInScope}, project-wide(json)={counts.CompileErrorProjectWideJson}, project-wide(console)={counts.CompileErrorProjectWideConsole?.ToString() ?? "n/a"}, discrepancy={counts.ConsoleVsJsonCompileErrorDiscrepancy}."
        };

        if (artifacts.JsonReportPath is not null)
            details.Add($"JSON report: {artifacts.JsonReportPath}");
        if (artifacts.HtmlReportPath is not null)
            details.Add($"HTML report: {artifacts.HtmlReportPath}");
        if (artifacts.ConsoleLogPath is not null)
            details.Add($"Console log: {artifacts.ConsoleLogPath}");

        var incompleteReasons = new List<string>();
        if (!discovery.IsMatch)
            incompleteReasons.Add($"test discovery mismatch ({string.Join("; ", discovery.Mismatches)})");
        if (counts.CompileErrorInScope > 0)
            incompleteReasons.Add($"{counts.CompileErrorInScope} in-scope compile error(s)");
        if (parsed.MissedOperators.Count > 0)
            incompleteReasons.Add($"missed expected operator(s): {string.Join(", ", parsed.MissedOperators)}");
        if (counts.Timeout > 0)
            incompleteReasons.Add($"{counts.Timeout} timed-out mutant(s)");
        if (parsed.RuntimeError > 0)
            incompleteReasons.Add($"{parsed.RuntimeError} runtime-error mutant(s)");
        if (totalInScope == 0)
            incompleteReasons.Add("0 in-scope arithmetic mutants generated");

        if (incompleteReasons.Count > 0)
        {
            details.AddRange(incompleteReasons.Select(r => $"Incomplete: {r}"));
            return (
                CheckOutcome.Incomplete,
                $"Stryker.NET generic arithmetic cross-check incomplete: {string.Join("; ", incompleteReasons)}.",
                details);
        }

        if (counts.Survived > 0 || counts.NoCoverage > 0)
        {
            return (
                CheckOutcome.Review,
                $"Advisory Stryker.NET cross-check requires review: {counts.Killed} killed, {counts.Survived} survived, {counts.NoCoverage} uncovered across {scope.Sites.Count} operator site(s).",
                details);
        }

        return (
            CheckOutcome.Pass,
            $"Stryker.NET generic arithmetic cross-check passed: all {counts.Killed} scalar/vector mutation(s) killed across {scope.Sites.Count} operator site(s) (discovery {discovery.BaselineDiscovered} tests reconciled).",
            details);
    }

    private static IReadOnlyList<string> BuildProbeDetails(ProcessExecutionResult probe)
    {
        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(probe.StdErr))
            lines.Add(probe.StdErr.Trim());
        if (!string.IsNullOrWhiteSpace(probe.StdOut))
            lines.Add(probe.StdOut.Trim());
        if (lines.Count == 0)
            lines.Add($"dotnet tool run dotnet-stryker exited with code {probe.Command.ExitCode}.");
        return lines;
    }
}
