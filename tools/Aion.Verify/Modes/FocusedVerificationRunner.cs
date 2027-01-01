using System.Diagnostics;
using Aion.Verify.Execution;
using Aion.Verify.Models;

namespace Aion.Verify.Modes;

public sealed record FocusedVerificationRequest(
    string RepositoryRoot,
    string ProjectPath,
    string Filter,
    bool Restore);

public sealed class FocusedVerificationRunner(
    IProcessRunner processRunner,
    IEnvironmentProbe environmentProbe)
{
    private const int MaxDiagnosticLines = 15;
    private readonly IProcessRunner _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));
    private readonly IEnvironmentProbe _environmentProbe = environmentProbe ?? throw new ArgumentNullException(nameof(environmentProbe));

    public async Task<VerificationReport> RunAsync(
        FocusedVerificationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var totalStopwatch = Stopwatch.StartNew();
        var repoRoot = Path.GetFullPath(request.RepositoryRoot);
        var projectFullPath = Path.IsPathRooted(request.ProjectPath)
            ? Path.GetFullPath(request.ProjectPath)
            : Path.GetFullPath(Path.Combine(repoRoot, request.ProjectPath));
        var displayProjectPath = GetDisplayPath(repoRoot, projectFullPath);

        var environment = await _environmentProbe.ProbeAsync(repoRoot, cancellationToken);
        var selection = new VerificationSelection(
            Mode: "focused",
            ProjectPath: displayProjectPath,
            Filter: request.Filter);

        var checks = new List<CheckResult>();

        var buildArgs = new List<string>
        {
            "build",
            displayProjectPath,
            "-c",
            "Release"
        };
        if (!request.Restore)
            buildArgs.Add("--no-restore");
        buildArgs.Add("-p:TreatWarningsAsErrors=true");
        buildArgs.Add("-p:WarningsNotAsErrors=CS1591");

        var buildExecution = await _processRunner.RunAsync("dotnet", buildArgs, repoRoot, cancellationToken);
        var buildPassed = buildExecution.Command.ExitCode == 0;
        var buildCheck = buildPassed
            ? new CheckResult(
                Name: "build",
                Description: "Fresh incremental Release build",
                Outcome: CheckOutcome.Pass,
                Elapsed: buildExecution.Command.Elapsed,
                Command: buildExecution.Command,
                Counts: null,
                Summary: "Fresh Release build succeeded.",
                Details: [])
            : new CheckResult(
                Name: "build",
                Description: "Fresh incremental Release build",
                Outcome: CheckOutcome.Fail,
                Elapsed: buildExecution.Command.Elapsed,
                Command: buildExecution.Command,
                Counts: null,
                Summary: $"Release build failed with exit code {buildExecution.Command.ExitCode}.",
                Details: ExtractBuildErrors(buildExecution));
        checks.Add(buildCheck);

        if (!buildPassed)
        {
            checks.Add(new CheckResult(
                Name: "test",
                Description: "Focused VSTest execution",
                Outcome: CheckOutcome.Blocked,
                Elapsed: TimeSpan.Zero,
                Command: null,
                Counts: null,
                Summary: "Blocked by failed build; stale binaries are never reused.",
                Details: []));
        }
        else
        {
            var testCheck = await RunFocusedTestAsync(repoRoot, displayProjectPath, request.Filter, cancellationToken);
            checks.Add(testCheck);
        }

        checks.Add(new CheckResult(
            Name: "unselected-checks",
            Description: "Checks outside focused scope",
            Outcome: CheckOutcome.NotRun,
            Elapsed: TimeSpan.Zero,
            Command: null,
            Counts: null,
            Summary: "Omitted in focused mode; only the selected project build and filtered tests ran.",
            Details: []));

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

    private async Task<CheckResult> RunFocusedTestAsync(
        string repoRoot,
        string displayProjectPath,
        string filter,
        CancellationToken cancellationToken)
    {
        var runId = Guid.NewGuid().ToString("N");
        var trxRelativeDirectory = $"TestResults/aion-verify/{runId}";
        var trxDirectory = Path.Combine(repoRoot, "TestResults", "aion-verify", runId);
        Directory.CreateDirectory(trxDirectory);

        try
        {
            var trxFileName = "results.trx";
            var testArgs = new List<string>
            {
                "test",
                displayProjectPath,
                "--no-build",
                "-c",
                "Release",
                "--filter",
                filter,
                "--logger",
                $"trx;LogFileName={trxFileName}",
                "--results-directory",
                trxRelativeDirectory,
                "--",
                "RunConfiguration.TreatNoTestsAsError=true"
            };

            var testExecution = await _processRunner.RunAsync("dotnet", testArgs, repoRoot, cancellationToken);
            var trxPath = FindTrxFile(trxDirectory, trxFileName);

            if (trxPath is not null)
            {
                TrxParseResult parsed;
                try
                {
                    parsed = TrxReportParser.ParseFile(trxPath);
                }
                catch (FormatException ex)
                {
                    var outcome = testExecution.Command.ExitCode == 0 ? CheckOutcome.Incomplete : CheckOutcome.Fail;
                    return new CheckResult(
                        Name: "test",
                        Description: "Focused VSTest execution",
                        Outcome: outcome,
                        Elapsed: testExecution.Command.Elapsed,
                        Command: testExecution.Command,
                        Counts: null,
                        Summary: $"TRX report could not be parsed: {ex.Message}",
                        Details: ExtractTestDiagnostics(testExecution));
                }

                var counts = parsed.Counts;
                if (counts.Failed > 0)
                {
                    return new CheckResult(
                        Name: "test",
                        Description: "Focused VSTest execution",
                        Outcome: CheckOutcome.Fail,
                        Elapsed: testExecution.Command.Elapsed,
                        Command: testExecution.Command,
                        Counts: counts,
                        Summary: $"{counts.Discovered} discovered, {counts.Passed} passed, {counts.Failed} failed, {counts.Skipped} skipped.",
                        Details: parsed.FailedTests.Take(MaxDiagnosticLines).ToArray());
                }

                if (counts.Discovered == 0)
                {
                    var diagnostics = ExtractTestDiagnostics(testExecution);
                    return new CheckResult(
                        Name: "test",
                        Description: "Focused VSTest execution",
                        Outcome: CheckOutcome.Fail,
                        Elapsed: testExecution.Command.Elapsed,
                        Command: testExecution.Command,
                        Counts: counts,
                        Summary: "No tests matched the filter (0 discovered).",
                        Details: diagnostics);
                }

                if (counts.Passed == 0 && counts.Skipped > 0)
                {
                    return new CheckResult(
                        Name: "test",
                        Description: "Focused VSTest execution",
                        Outcome: CheckOutcome.Skipped,
                        Elapsed: testExecution.Command.Elapsed,
                        Command: testExecution.Command,
                        Counts: counts,
                        Summary: $"All {counts.Skipped} matched test(s) were skipped; 0 executed.",
                        Details: []);
                }

                if (testExecution.Command.ExitCode != 0)
                {
                    return new CheckResult(
                        Name: "test",
                        Description: "Focused VSTest execution",
                        Outcome: CheckOutcome.Fail,
                        Elapsed: testExecution.Command.Elapsed,
                        Command: testExecution.Command,
                        Counts: counts,
                        Summary: $"VSTest exited with code {testExecution.Command.ExitCode}.",
                        Details: ExtractTestDiagnostics(testExecution));
                }

                if (counts.Skipped > 0)
                {
                    return new CheckResult(
                        Name: "test",
                        Description: "Focused VSTest execution",
                        Outcome: CheckOutcome.Incomplete,
                        Elapsed: testExecution.Command.Elapsed,
                        Command: testExecution.Command,
                        Counts: counts,
                        Summary: $"{counts.Discovered} discovered, {counts.Passed} passed, 0 failed, {counts.Skipped} skipped (partial evidence).",
                        Details: []);
                }

                if (counts.Passed == 0)
                {
                    return new CheckResult(
                        Name: "test",
                        Description: "Focused VSTest execution",
                        Outcome: CheckOutcome.Incomplete,
                        Elapsed: testExecution.Command.Elapsed,
                        Command: testExecution.Command,
                        Counts: counts,
                        Summary: $"{counts.Discovered} discovered, 0 passed, 0 failed, {counts.Skipped} skipped (no passing tests).",
                        Details: []);
                }

                return new CheckResult(
                    Name: "test",
                    Description: "Focused VSTest execution",
                    Outcome: CheckOutcome.Pass,
                    Elapsed: testExecution.Command.Elapsed,
                    Command: testExecution.Command,
                    Counts: counts,
                    Summary: $"{counts.Discovered} discovered, {counts.Passed} passed, 0 failed, 0 skipped.",
                    Details: []);
            }

            if (testExecution.Command.ExitCode != 0)
            {
                var diagnostics = ExtractTestDiagnostics(testExecution);
                var summary = diagnostics.FirstOrDefault()
                    ?? $"VSTest failed with exit code {testExecution.Command.ExitCode} and produced no TRX report.";
                return new CheckResult(
                    Name: "test",
                    Description: "Focused VSTest execution",
                    Outcome: CheckOutcome.Fail,
                    Elapsed: testExecution.Command.Elapsed,
                    Command: testExecution.Command,
                    Counts: null,
                    Summary: summary,
                    Details: diagnostics);
            }

            return new CheckResult(
                Name: "test",
                Description: "Focused VSTest execution",
                Outcome: CheckOutcome.Incomplete,
                Elapsed: testExecution.Command.Elapsed,
                Command: testExecution.Command,
                Counts: null,
                Summary: "VSTest exited 0 without producing a TRX report; discovered test counts could not be verified.",
                Details: ExtractTestDiagnostics(testExecution));
        }
        finally
        {
            TryDeleteDirectory(trxDirectory);
        }
    }

    private static (CheckOutcome Overall, int ExitCode) ComputeOverallOutcome(IReadOnlyList<CheckResult> checks)
    {
        if (checks.Any(c => c.Outcome == CheckOutcome.Fail))
            return (CheckOutcome.Fail, 1);
        if (checks.Any(c => c.Outcome == CheckOutcome.Blocked))
            return (CheckOutcome.Blocked, 1);
        if (checks.Any(c => c.Outcome is CheckOutcome.Incomplete or CheckOutcome.Skipped))
            return (CheckOutcome.Incomplete, 1);
        if (checks.Any(c => c.Outcome == CheckOutcome.Review))
            return (CheckOutcome.Review, 0);
        return (CheckOutcome.Pass, 0);
    }

    private static string GetDisplayPath(string repoRoot, string fullPath)
    {
        var relative = Path.GetRelativePath(repoRoot, fullPath);
        if (!relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative))
            return relative.Replace('\\', '/');
        return fullPath;
    }

    private static string? FindTrxFile(string directory, string preferredFileName)
    {
        var preferred = Path.Combine(directory, preferredFileName);
        if (File.Exists(preferred))
            return preferred;

        return Directory.Exists(directory)
            ? Directory.EnumerateFiles(directory, "*.trx", SearchOption.AllDirectories).FirstOrDefault()
            : null;
    }

    private static IReadOnlyList<string> ExtractBuildErrors(ProcessExecutionResult execution)
    {
        var lines = CombineLines(execution.StdOut, execution.StdErr);
        var errors = lines
            .Where(line => line.Contains(": error ", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("error ", StringComparison.OrdinalIgnoreCase)
                || line.Contains("MSB", StringComparison.Ordinal) && line.Contains("error", StringComparison.OrdinalIgnoreCase)
                || line.Contains("NETSDK", StringComparison.Ordinal) && line.Contains("error", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.Ordinal)
            .Take(MaxDiagnosticLines)
            .ToArray();

        return errors.Length > 0 ? errors : lines.TakeLast(Math.Min(5, lines.Count)).ToArray();
    }

    private static IReadOnlyList<string> ExtractTestDiagnostics(ProcessExecutionResult execution)
    {
        var lines = CombineLines(execution.StdOut, execution.StdErr);
        var interesting = lines
            .Where(line =>
                line.Contains("Incorrect format", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("TestCaseFilter", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("No test matches", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("No test is available", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("TreatNoTestsAsError", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("error", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("Failed", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.Ordinal)
            .Take(MaxDiagnosticLines)
            .ToArray();

        return interesting.Length > 0 ? interesting : lines.TakeLast(Math.Min(5, lines.Count)).ToArray();
    }

    private static List<string> CombineLines(string stdOut, string stdErr)
    {
        var result = new List<string>();
        foreach (var source in new[] { stdErr, stdOut })
        {
            if (string.IsNullOrWhiteSpace(source))
                continue;
            foreach (var raw in source.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                var trimmed = raw.Trim();
                if (trimmed.Length > 0)
                    result.Add(trimmed);
            }
        }

        return result;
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
            // Best-effort cleanup of per-run TRX folder.
        }
    }
}
