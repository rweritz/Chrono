using System.Diagnostics;
using System.Text.Json;
using System.Xml.Linq;
using Aion.Verify.Execution;
using Aion.Verify.Models;

namespace Aion.Verify.Modes;

public sealed record FullVerificationRequest(
    string RepositoryRoot,
    bool VerifyDocPackages,
    IReadOnlyList<string> KnownFailures);

public sealed class FullVerificationRunner(
    IProcessRunner processRunner,
    IEnvironmentProbe environmentProbe,
    IHostEnvironment hostEnvironment)
{
    private const int MaxDiagnosticLines = 20;
    private const string PostgresTestProjectName = "Aion.EntityFrameworkCore.PostgreSQL.Test";

    private readonly IProcessRunner _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));
    private readonly IEnvironmentProbe _environmentProbe = environmentProbe ?? throw new ArgumentNullException(nameof(environmentProbe));
    private readonly IHostEnvironment _hostEnvironment = hostEnvironment ?? throw new ArgumentNullException(nameof(hostEnvironment));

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

        var pythonCommand = ResolvePythonCommand();

        // 1. CI configuration check
        checks.Add(await RunConfigurationCheckAsync(repoRoot, pythonCommand, cancellationToken));

        // 2. Lean build and vector freshness
        var (leanBuild, leanVectors) = await RunLeanChecksAsync(repoRoot, cancellationToken);
        checks.Add(leanBuild);
        checks.Add(leanVectors);

        // 3. Solution restore and Release build with CI warning policy
        var restoreCheck = await RunRestoreCheckAsync(repoRoot, cancellationToken);
        checks.Add(restoreCheck);

        var buildCheck = await RunBuildCheckAsync(repoRoot, restorePassed: restoreCheck.Outcome == CheckOutcome.Pass, cancellationToken);
        checks.Add(buildCheck);
        var buildPassed = buildCheck.Outcome == CheckOutcome.Pass;

        // 4. Package validation and isolated NuGet consumers
        var packCheck = await RunPackCheckAsync(repoRoot, buildPassed, cancellationToken);
        checks.Add(packCheck);

        var consumerCheck = await RunPackageConsumersCheckAsync(
            repoRoot,
            buildPassed,
            packPassed: packCheck.Outcome == CheckOutcome.Pass,
            cancellationToken);
        checks.Add(consumerCheck);

        // 5. All solution test projects (serial, -m:1, discovery safeguards, PostgreSQL prerequisite check)
        var testChecks = await RunSolutionTestsAsync(repoRoot, buildPassed, request.KnownFailures, cancellationToken);
        checks.AddRange(testChecks);

        // 6. PostgreSQL storage example
        checks.Add(await RunPostgresExampleAsync(repoRoot, buildPassed, cancellationToken));

        // 7. Documentation checks (dotnet tool restore + scripts/docs.py)
        var docsToolCheck = await RunDocsToolRestoreAsync(repoRoot, cancellationToken);
        checks.Add(docsToolCheck);

        checks.Add(await RunDocsCheckAsync(
            repoRoot,
            pythonCommand,
            docsToolRestored: docsToolCheck.Outcome == CheckOutcome.Pass,
            verifyDocPackages: request.VerifyDocPackages,
            cancellationToken));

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

    private string? ResolvePythonCommand()
    {
        if (_hostEnvironment.FindExecutable("python") is not null)
            return "python";
        if (_hostEnvironment.FindExecutable("python3") is not null)
            return "python3";
        return null;
    }

    private async Task<CheckResult> RunConfigurationCheckAsync(
        string repoRoot,
        string? pythonCommand,
        CancellationToken cancellationToken)
    {
        const string name = "configuration";
        const string description = "CI configuration, test discovery, and workflow permissions";

        var scriptPath = Path.Combine(repoRoot, "scripts", "check_ci.py");
        if (!File.Exists(scriptPath))
        {
            return new CheckResult(
                Name: name,
                Description: description,
                Outcome: CheckOutcome.Fail,
                Elapsed: TimeSpan.Zero,
                Command: null,
                Counts: null,
                Summary: "Missing scripts/check_ci.py.",
                Details: []);
        }

        if (pythonCommand is null)
        {
            return new CheckResult(
                Name: name,
                Description: description,
                Outcome: CheckOutcome.Blocked,
                Elapsed: TimeSpan.Zero,
                Command: null,
                Counts: null,
                Summary: "Python executable ('python' or 'python3') was not found on PATH.",
                Details: ["Install Python 3.12+ with PyYAML (python -m pip install --only-binary=:all: PyYAML==6.0.3)."]);
        }

        var execution = await _processRunner.RunAsync(pythonCommand, ["scripts/check_ci.py"], repoRoot, cancellationToken);
        if (execution.Command.ExitCode == 0)
        {
            return new CheckResult(
                Name: name,
                Description: description,
                Outcome: CheckOutcome.Pass,
                Elapsed: execution.Command.Elapsed,
                Command: execution.Command,
                Counts: null,
                Summary: "CI configuration, test discovery, workflow permissions, and release metadata passed.",
                Details: []);
        }

        var combinedOutput = $"{execution.StdErr}\n{execution.StdOut}";
        if (combinedOutput.Contains("No module named 'yaml'", StringComparison.OrdinalIgnoreCase))
        {
            return new CheckResult(
                Name: name,
                Description: description,
                Outcome: CheckOutcome.Blocked,
                Elapsed: execution.Command.Elapsed,
                Command: execution.Command,
                Counts: null,
                Summary: "Python module 'yaml' (PyYAML) is not installed.",
                Details: ["Install PyYAML: python -m pip install --only-binary=:all: PyYAML==6.0.3"]);
        }

        if (combinedOutput.Contains("Python was not found", StringComparison.OrdinalIgnoreCase))
        {
            return new CheckResult(
                Name: name,
                Description: description,
                Outcome: CheckOutcome.Blocked,
                Elapsed: execution.Command.Elapsed,
                Command: execution.Command,
                Counts: null,
                Summary: "Python executable is unavailable (Windows Store alias stub).",
                Details: ["Install Python 3.12+ and PyYAML==6.0.3."]);
        }

        return new CheckResult(
            Name: name,
            Description: description,
            Outcome: CheckOutcome.Fail,
            Elapsed: execution.Command.Elapsed,
            Command: execution.Command,
            Counts: null,
            Summary: $"scripts/check_ci.py failed with exit code {execution.Command.ExitCode}.",
            Details: ExtractTailDiagnostics(execution));
    }

    private async Task<(CheckResult Build, CheckResult Vectors)> RunLeanChecksAsync(
        string repoRoot,
        CancellationToken cancellationToken)
    {
        const string buildName = "lean-build";
        const string buildDesc = "Lean proof build (verification/)";
        const string vectorsName = "lean-vectors";
        const string vectorsDesc = "Lean vector freshness check (verification/)";

        var verificationDir = Path.Combine(repoRoot, "verification");
        if (!Directory.Exists(verificationDir))
        {
            var missingBuild = new CheckResult(buildName, buildDesc, CheckOutcome.Fail, TimeSpan.Zero, null, null, "Missing verification/ directory.", []);
            var blockedVectors = new CheckResult(vectorsName, vectorsDesc, CheckOutcome.Blocked, TimeSpan.Zero, null, null, "Blocked because verification/ directory is missing.", []);
            return (missingBuild, blockedVectors);
        }

        if (_hostEnvironment.FindExecutable("lake") is null)
        {
            const string hint = "Lean toolchain ('lake') is not installed or not on PATH. Install the toolchain in verification/lean-toolchain or rely on CI lean-verification.";
            var blockedBuild = new CheckResult(buildName, buildDesc, CheckOutcome.Blocked, TimeSpan.Zero, null, null, hint, []);
            var blockedVectors = new CheckResult(vectorsName, vectorsDesc, CheckOutcome.Blocked, TimeSpan.Zero, null, null, hint, []);
            return (blockedBuild, blockedVectors);
        }

        var buildExec = await _processRunner.RunAsync("lake", ["build"], verificationDir, cancellationToken);
        if (buildExec.Command.ExitCode != 0)
        {
            var failedBuild = new CheckResult(
                buildName,
                buildDesc,
                CheckOutcome.Fail,
                buildExec.Command.Elapsed,
                buildExec.Command,
                null,
                $"lake build failed with exit code {buildExec.Command.ExitCode}.",
                ExtractTailDiagnostics(buildExec));
            var blockedVectors = new CheckResult(
                vectorsName,
                vectorsDesc,
                CheckOutcome.Blocked,
                TimeSpan.Zero,
                null,
                null,
                "Blocked by failed lean-build.",
                []);
            return (failedBuild, blockedVectors);
        }

        var passedBuild = new CheckResult(
            buildName,
            buildDesc,
            CheckOutcome.Pass,
            buildExec.Command.Elapsed,
            buildExec.Command,
            null,
            "Lean proofs built cleanly.",
            []);

        var vectorsExec = await _processRunner.RunAsync("lake", ["exe", "vectors", "--check"], verificationDir, cancellationToken);
        var vectorsResult = vectorsExec.Command.ExitCode == 0
            ? new CheckResult(
                vectorsName,
                vectorsDesc,
                CheckOutcome.Pass,
                vectorsExec.Command.Elapsed,
                vectorsExec.Command,
                null,
                "Checked-in Lean vectors match the proof models.",
                [])
            : new CheckResult(
                vectorsName,
                vectorsDesc,
                CheckOutcome.Fail,
                vectorsExec.Command.Elapsed,
                vectorsExec.Command,
                null,
                $"lake exe vectors --check failed with exit code {vectorsExec.Command.ExitCode}.",
                ExtractTailDiagnostics(vectorsExec));

        return (passedBuild, vectorsResult);
    }

    private async Task<CheckResult> RunRestoreCheckAsync(
        string repoRoot,
        CancellationToken cancellationToken)
    {
        const string name = "restore";
        const string description = "NuGet restore for Aion.slnx";

        if (!File.Exists(Path.Combine(repoRoot, "Aion.slnx")))
        {
            return new CheckResult(name, description, CheckOutcome.Fail, TimeSpan.Zero, null, null, "Missing Aion.slnx at repository root.", []);
        }

        var execution = await _processRunner.RunAsync("dotnet", ["restore", "Aion.slnx"], repoRoot, cancellationToken);
        return execution.Command.ExitCode == 0
            ? new CheckResult(name, description, CheckOutcome.Pass, execution.Command.Elapsed, execution.Command, null, "Solution NuGet restore succeeded.", [])
            : new CheckResult(name, description, CheckOutcome.Fail, execution.Command.Elapsed, execution.Command, null, $"dotnet restore failed with exit code {execution.Command.ExitCode}.", ExtractBuildErrors(execution));
    }

    private async Task<CheckResult> RunBuildCheckAsync(
        string repoRoot,
        bool restorePassed,
        CancellationToken cancellationToken)
    {
        const string name = "build";
        const string description = "Release build with CI warning policy (Aion.slnx)";

        if (!restorePassed)
        {
            return new CheckResult(name, description, CheckOutcome.Blocked, TimeSpan.Zero, null, null, "Blocked by failed restore.", []);
        }

        string[] args =
        [
            "build",
            "Aion.slnx",
            "--no-restore",
            "-c",
            "Release",
            "-p:TreatWarningsAsErrors=true",
            "-p:WarningsNotAsErrors=CS1591"
        ];

        var execution = await _processRunner.RunAsync("dotnet", args, repoRoot, cancellationToken);
        return execution.Command.ExitCode == 0
            ? new CheckResult(name, description, CheckOutcome.Pass, execution.Command.Elapsed, execution.Command, null, "Release build succeeded with TreatWarningsAsErrors=true (excluding CS1591).", [])
            : new CheckResult(name, description, CheckOutcome.Fail, execution.Command.Elapsed, execution.Command, null, $"Release build failed with exit code {execution.Command.ExitCode}.", ExtractBuildErrors(execution));
    }

    private async Task<CheckResult> RunPackCheckAsync(
        string repoRoot,
        bool buildPassed,
        CancellationToken cancellationToken)
    {
        const string name = "pack";
        const string description = "Pack all library packages (src/*/*.csproj)";

        if (!buildPassed)
        {
            return new CheckResult(
                name,
                description,
                CheckOutcome.Blocked,
                TimeSpan.Zero,
                null,
                null,
                "Blocked by failed build; build output is only reused after a matching successful build in this invocation.",
                []);
        }

        var libraryProjects = DiscoverLibraryProjects(repoRoot);
        if (libraryProjects.Count == 0)
        {
            return new CheckResult(name, description, CheckOutcome.Fail, TimeSpan.Zero, null, null, "No library projects found under src/*/*.csproj.", []);
        }

        var runId = Guid.NewGuid().ToString("N");
        var relativeOutDir = $"artifacts/verify-packages/{runId}";
        var fullOutDir = Path.Combine(repoRoot, "artifacts", "verify-packages", runId);
        Directory.CreateDirectory(fullOutDir);

        var stopwatch = Stopwatch.StartNew();
        CommandRecord? lastCommand = null;
        var packedNames = new List<string>();

        try
        {
            foreach (var projectRelPath in libraryProjects)
            {
                var execution = await _processRunner.RunAsync(
                    "dotnet",
                    ["pack", projectRelPath, "--no-build", "-c", "Release", "--output", relativeOutDir],
                    repoRoot,
                    cancellationToken);
                lastCommand = execution.Command;

                if (execution.Command.ExitCode != 0)
                {
                    stopwatch.Stop();
                    return new CheckResult(
                        name,
                        description,
                        CheckOutcome.Fail,
                        stopwatch.Elapsed,
                        execution.Command,
                        null,
                        $"dotnet pack failed for {projectRelPath} with exit code {execution.Command.ExitCode}.",
                        ExtractBuildErrors(execution));
                }

                packedNames.Add(Path.GetFileNameWithoutExtension(projectRelPath));
            }

            var packageFiles = Directory.EnumerateFiles(fullOutDir, "*.nupkg", SearchOption.TopDirectoryOnly).ToArray();
            stopwatch.Stop();

            if (packageFiles.Length < libraryProjects.Count)
            {
                return new CheckResult(
                    name,
                    description,
                    CheckOutcome.Fail,
                    stopwatch.Elapsed,
                    lastCommand,
                    null,
                    $"Expected at least {libraryProjects.Count} .nupkg files but found {packageFiles.Length}.",
                    []);
            }

            return new CheckResult(
                name,
                description,
                CheckOutcome.Pass,
                stopwatch.Elapsed,
                lastCommand,
                null,
                $"Packed {packedNames.Count} library packages: {string.Join(", ", packedNames)}.",
                []);
        }
        finally
        {
            TryDeleteDirectory(fullOutDir);
        }
    }

    private async Task<CheckResult> RunPackageConsumersCheckAsync(
        string repoRoot,
        bool buildPassed,
        bool packPassed,
        CancellationToken cancellationToken)
    {
        const string name = "package-consumers";
        const string description = "Isolated NuGet package consumers (scripts/verify-packages.sh)";

        if (!buildPassed)
        {
            return new CheckResult(name, description, CheckOutcome.Blocked, TimeSpan.Zero, null, null, "Blocked by failed build.", []);
        }

        if (!packPassed)
        {
            return new CheckResult(name, description, CheckOutcome.Blocked, TimeSpan.Zero, null, null, "Blocked by failed pack.", []);
        }

        if (!File.Exists(Path.Combine(repoRoot, "scripts", "verify-packages.sh")))
        {
            return new CheckResult(name, description, CheckOutcome.Fail, TimeSpan.Zero, null, null, "Missing scripts/verify-packages.sh.", []);
        }

        var bashExecutable = _hostEnvironment.FindExecutable("bash");
        if (bashExecutable is null)
        {
            return new CheckResult(
                name,
                description,
                CheckOutcome.Blocked,
                TimeSpan.Zero,
                null,
                null,
                "'bash' is not installed or not on PATH; cannot run scripts/verify-packages.sh.",
                []);
        }

        var artifactsDir = Path.Combine(repoRoot, "artifacts");
        var existingCheckDirs = Directory.Exists(artifactsDir)
            ? Directory.EnumerateDirectories(artifactsDir, "package-check.*").ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            var execution = await _processRunner.RunAsync(bashExecutable, ["scripts/verify-packages.sh"], repoRoot, cancellationToken);
            if (execution.Command.ExitCode != 0)
            {
                var firstOutput = $"{execution.StdErr}\n{execution.StdOut}";
                if (firstOutput.Contains("invalid option name", StringComparison.OrdinalIgnoreCase) &&
                    firstOutput.Contains("pipefail", StringComparison.OrdinalIgnoreCase))
                {
                    var retry = await _processRunner.RunAsync(bashExecutable, ["-o", "igncr", "scripts/verify-packages.sh"], repoRoot, cancellationToken);
                    var retryOutput = $"{retry.StdErr}\n{retry.StdOut}";
                    if (retry.Command.ExitCode == 0 ||
                        !(retryOutput.Contains("igncr", StringComparison.OrdinalIgnoreCase) &&
                          retryOutput.Contains("invalid option name", StringComparison.OrdinalIgnoreCase)))
                    {
                        execution = retry;
                    }
                }
            }

            if (execution.Command.ExitCode == 0)
            {
                var passedContracts = execution.StdOut
                    .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                    .Count(line => line.Contains("package contract passed", StringComparison.OrdinalIgnoreCase));
                var summary = passedContracts > 0
                    ? $"{passedContracts} isolated package consumer contract(s) passed."
                    : "Isolated NuGet package consumer checks passed.";

                return new CheckResult(name, description, CheckOutcome.Pass, execution.Command.Elapsed, execution.Command, null, summary, []);
            }

            var combinedOutput = $"{execution.StdErr}\n{execution.StdOut}";
            if (combinedOutput.Contains("no installed distributions", StringComparison.OrdinalIgnoreCase))
            {
                return new CheckResult(
                    name,
                    description,
                    CheckOutcome.Blocked,
                    execution.Command.Elapsed,
                    execution.Command,
                    null,
                    "'bash' resolved to an unconfigured WSL stub; install Git Bash or a WSL distribution to run scripts/verify-packages.sh.",
                    ExtractTailDiagnostics(execution));
            }

            return new CheckResult(
                name,
                description,
                CheckOutcome.Fail,
                execution.Command.Elapsed,
                execution.Command,
                null,
                $"scripts/verify-packages.sh failed with exit code {execution.Command.ExitCode}.",
                ExtractTailDiagnostics(execution));
        }
        finally
        {
            if (Directory.Exists(artifactsDir))
            {
                foreach (var dir in Directory.EnumerateDirectories(artifactsDir, "package-check.*"))
                {
                    if (!existingCheckDirs.Contains(dir))
                        TryDeleteDirectory(dir);
                }
            }
        }
    }

    private async Task<IReadOnlyList<CheckResult>> RunSolutionTestsAsync(
        string repoRoot,
        bool buildPassed,
        IReadOnlyList<string> knownFailures,
        CancellationToken cancellationToken)
    {
        var testProjects = DiscoverSolutionTestProjects(repoRoot);
        if (testProjects.Count == 0)
        {
            return
            [
                new CheckResult(
                    Name: "test:solution",
                    Description: "Solution test discovery (Aion.slnx)",
                    Outcome: CheckOutcome.Fail,
                    Elapsed: TimeSpan.Zero,
                    Command: null,
                    Counts: null,
                    Summary: "No test projects were discovered in Aion.slnx.",
                    Details: [])
            ];
        }

        var runId = Guid.NewGuid().ToString("N");
        var runRoot = Path.Combine(repoRoot, "TestResults", "aion-verify", runId);
        var results = new List<CheckResult>(testProjects.Count);

        try
        {
            foreach (var projectRelPath in testProjects)
            {
                var projectName = Path.GetFileNameWithoutExtension(projectRelPath);
                var checkName = $"test:{projectName}";
                var description = $"Serial Release VSTest ({projectRelPath})";

                if (!buildPassed)
                {
                    results.Add(new CheckResult(
                        Name: checkName,
                        Description: description,
                        Outcome: CheckOutcome.Blocked,
                        Elapsed: TimeSpan.Zero,
                        Command: null,
                        Counts: null,
                        Summary: "Blocked by failed build; stale binaries are never reused.",
                        Details: []));
                    continue;
                }

                if (projectName.Equals(PostgresTestProjectName, StringComparison.OrdinalIgnoreCase) &&
                    string.IsNullOrWhiteSpace(_hostEnvironment.GetEnvironmentVariable("AION_TEST_POSTGRES")))
                {
                    results.Add(new CheckResult(
                        Name: checkName,
                        Description: description,
                        Outcome: CheckOutcome.Blocked,
                        Elapsed: TimeSpan.Zero,
                        Command: null,
                        Counts: null,
                        Summary: "Prerequisite environment variable AION_TEST_POSTGRES is not set; PostgreSQL tests require a PostgreSQL 14+ server with CREATEDB.",
                        Details: ["Set AION_TEST_POSTGRES (for example Host=127.0.0.1;Database=postgres;Username=postgres;Password=local-test) and re-run."]));
                    continue;
                }

                var projectTrxRelDir = $"TestResults/aion-verify/{runId}/{projectName}";
                var projectTrxFullDir = Path.Combine(runRoot, projectName);
                Directory.CreateDirectory(projectTrxFullDir);

                results.Add(await RunSingleTestProjectAsync(
                    repoRoot,
                    checkName,
                    description,
                    projectRelPath,
                    projectTrxRelDir,
                    projectTrxFullDir,
                    knownFailures,
                    cancellationToken));
            }
        }
        finally
        {
            TryDeleteDirectory(runRoot);
        }

        return results;
    }

    private async Task<CheckResult> RunSingleTestProjectAsync(
        string repoRoot,
        string checkName,
        string description,
        string projectRelPath,
        string trxRelDir,
        string trxFullDir,
        IReadOnlyList<string> knownFailures,
        CancellationToken cancellationToken)
    {
        const string trxFileName = "results.trx";
        string[] args =
        [
            "test",
            projectRelPath,
            "-m:1",
            "--no-build",
            "-c",
            "Release",
            "--logger",
            $"trx;LogFileName={trxFileName}",
            "--results-directory",
            trxRelDir,
            "--",
            "RunConfiguration.TreatNoTestsAsError=true"
        ];

        var execution = await _processRunner.RunAsync("dotnet", args, repoRoot, cancellationToken);
        var trxPath = FindTrxFile(trxFullDir, trxFileName);

        if (trxPath is not null)
        {
            TrxParseResult parsed;
            try
            {
                parsed = TrxReportParser.ParseFile(trxPath);
            }
            catch (FormatException ex)
            {
                var outcome = execution.Command.ExitCode == 0 ? CheckOutcome.Incomplete : CheckOutcome.Fail;
                return new CheckResult(
                    checkName,
                    description,
                    outcome,
                    execution.Command.Elapsed,
                    execution.Command,
                    null,
                    $"TRX report could not be parsed: {ex.Message}",
                    ExtractTailDiagnostics(execution));
            }

            var counts = parsed.Counts;
            if (counts.Failed > 0)
            {
                var (unexpected, matchedKnown) = PartitionFailures(parsed, knownFailures);
                var summary = matchedKnown.Count > 0
                    ? $"{counts.Discovered} discovered, {counts.Passed} passed, {counts.Failed} failed ({matchedKnown.Count} known/pre-existing, {unexpected.Count} unexpected), {counts.Skipped} skipped."
                    : $"{counts.Discovered} discovered, {counts.Passed} passed, {counts.Failed} failed, {counts.Skipped} skipped.";

                return new CheckResult(
                    Name: checkName,
                    Description: description,
                    Outcome: CheckOutcome.Fail,
                    Elapsed: execution.Command.Elapsed,
                    Command: execution.Command,
                    Counts: counts,
                    Summary: summary,
                    Details: unexpected.Take(MaxDiagnosticLines).ToArray(),
                    KnownFailures: matchedKnown.Count > 0 ? matchedKnown.Take(MaxDiagnosticLines).ToArray() : null);
            }

            if (counts.Discovered == 0)
            {
                return new CheckResult(
                    checkName,
                    description,
                    CheckOutcome.Fail,
                    execution.Command.Elapsed,
                    execution.Command,
                    counts,
                    "No tests were discovered (0 discovered).",
                    ExtractTailDiagnostics(execution));
            }

            if (counts.Passed == 0 && counts.Skipped > 0)
            {
                return new CheckResult(
                    checkName,
                    description,
                    CheckOutcome.Skipped,
                    execution.Command.Elapsed,
                    execution.Command,
                    counts,
                    $"All {counts.Skipped} discovered test(s) were skipped; 0 executed.",
                    []);
            }

            if (execution.Command.ExitCode != 0)
            {
                return new CheckResult(
                    checkName,
                    description,
                    CheckOutcome.Fail,
                    execution.Command.Elapsed,
                    execution.Command,
                    counts,
                    $"VSTest exited with code {execution.Command.ExitCode}.",
                    ExtractTailDiagnostics(execution));
            }

            if (counts.Skipped > 0)
            {
                return new CheckResult(
                    checkName,
                    description,
                    CheckOutcome.Incomplete,
                    execution.Command.Elapsed,
                    execution.Command,
                    counts,
                    $"{counts.Discovered} discovered, {counts.Passed} passed, 0 failed, {counts.Skipped} skipped (partial evidence).",
                    []);
            }

            if (counts.Passed == 0)
            {
                return new CheckResult(
                    checkName,
                    description,
                    CheckOutcome.Incomplete,
                    execution.Command.Elapsed,
                    execution.Command,
                    counts,
                    $"{counts.Discovered} discovered, 0 passed, 0 failed, {counts.Skipped} skipped (no passing tests).",
                    []);
            }

            return new CheckResult(
                checkName,
                description,
                CheckOutcome.Pass,
                execution.Command.Elapsed,
                execution.Command,
                counts,
                $"{counts.Discovered} discovered, {counts.Passed} passed, 0 failed, 0 skipped.",
                []);
        }

        if (execution.Command.ExitCode != 0)
        {
            var diagnostics = ExtractTailDiagnostics(execution);
            return new CheckResult(
                checkName,
                description,
                CheckOutcome.Fail,
                execution.Command.Elapsed,
                execution.Command,
                null,
                diagnostics.FirstOrDefault() ?? $"VSTest failed with exit code {execution.Command.ExitCode} and produced no TRX report.",
                diagnostics);
        }

        return new CheckResult(
            checkName,
            description,
            CheckOutcome.Incomplete,
            execution.Command.Elapsed,
            execution.Command,
            null,
            "VSTest exited 0 without producing a TRX report; discovered test counts could not be verified.",
            ExtractTailDiagnostics(execution));
    }

    private async Task<CheckResult> RunPostgresExampleAsync(
        string repoRoot,
        bool buildPassed,
        CancellationToken cancellationToken)
    {
        const string name = "postgres-example";
        const string description = "PostgreSQL storage example (examples/PostgreSQL)";

        if (!buildPassed)
        {
            return new CheckResult(name, description, CheckOutcome.Blocked, TimeSpan.Zero, null, null, "Blocked by failed build; stale binaries are never reused.", []);
        }

        if (!Directory.Exists(Path.Combine(repoRoot, "examples", "PostgreSQL")))
        {
            return new CheckResult(name, description, CheckOutcome.Fail, TimeSpan.Zero, null, null, "Missing examples/PostgreSQL directory.", []);
        }

        if (string.IsNullOrWhiteSpace(_hostEnvironment.GetEnvironmentVariable("AION_POSTGRES")))
        {
            return new CheckResult(
                name,
                description,
                CheckOutcome.Blocked,
                TimeSpan.Zero,
                null,
                null,
                "Prerequisite environment variable AION_POSTGRES is not set; PostgreSQL storage example requires a PostgreSQL server.",
                ["Set AION_POSTGRES (for example Host=127.0.0.1;Username=postgres;Password=local-test) and re-run."]);
        }

        var execution = await _processRunner.RunAsync(
            "dotnet",
            ["run", "--project", "examples/PostgreSQL", "--no-build", "-c", "Release"],
            repoRoot,
            cancellationToken);

        return execution.Command.ExitCode == 0
            ? new CheckResult(name, description, CheckOutcome.Pass, execution.Command.Elapsed, execution.Command, null, "PostgreSQL storage example ran and cleaned up its temporary database.", [])
            : new CheckResult(name, description, CheckOutcome.Fail, execution.Command.Elapsed, execution.Command, null, $"PostgreSQL storage example failed with exit code {execution.Command.ExitCode}.", ExtractTailDiagnostics(execution));
    }

    private async Task<CheckResult> RunDocsToolRestoreAsync(
        string repoRoot,
        CancellationToken cancellationToken)
    {
        const string name = "docs-tool-restore";
        const string description = "Restore local .NET documentation tools (docfx)";

        if (!File.Exists(Path.Combine(repoRoot, ".config", "dotnet-tools.json")))
        {
            return new CheckResult(
                name,
                description,
                CheckOutcome.Blocked,
                TimeSpan.Zero,
                null,
                null,
                "Missing .config/dotnet-tools.json tool manifest.",
                []);
        }

        var execution = await _processRunner.RunAsync("dotnet", ["tool", "restore"], repoRoot, cancellationToken);
        return execution.Command.ExitCode == 0
            ? new CheckResult(name, description, CheckOutcome.Pass, execution.Command.Elapsed, execution.Command, null, "Local .NET tools restored (docfx ready).", [])
            : new CheckResult(name, description, CheckOutcome.Fail, execution.Command.Elapsed, execution.Command, null, $"dotnet tool restore failed with exit code {execution.Command.ExitCode}.", ExtractTailDiagnostics(execution));
    }

    private async Task<CheckResult> RunDocsCheckAsync(
        string repoRoot,
        string? pythonCommand,
        bool docsToolRestored,
        bool verifyDocPackages,
        CancellationToken cancellationToken)
    {
        const string name = "docs";
        const string description = "Documentation build, runnable examples, and link validation (scripts/docs.py)";

        if (!File.Exists(Path.Combine(repoRoot, "scripts", "docs.py")))
        {
            return new CheckResult(name, description, CheckOutcome.Fail, TimeSpan.Zero, null, null, "Missing scripts/docs.py.", []);
        }

        if (pythonCommand is null)
        {
            return new CheckResult(name, description, CheckOutcome.Blocked, TimeSpan.Zero, null, null, "Python executable ('python' or 'python3') was not found on PATH.", []);
        }

        if (!docsToolRestored)
        {
            return new CheckResult(name, description, CheckOutcome.Blocked, TimeSpan.Zero, null, null, "Blocked because local documentation tools (docfx) were not restored.", []);
        }

        var missingTags = await FindMissingReleaseTagsAsync(repoRoot, cancellationToken);
        if (missingTags.Count > 0)
        {
            return new CheckResult(
                name,
                description,
                CheckOutcome.Blocked,
                TimeSpan.Zero,
                null,
                null,
                $"Missing local git release tag(s) required by docs/releases.json: {string.Join(", ", missingTags)}.",
                ["Fetch release tags before building multi-version docs: git fetch origin --tags"]);
        }

        var args = verifyDocPackages
            ? new[] { "scripts/docs.py", "--verify-packages" }
            : new[] { "scripts/docs.py" };

        var execution = await _processRunner.RunAsync(pythonCommand, args, repoRoot, cancellationToken);
        return execution.Command.ExitCode == 0
            ? new CheckResult(name, description, CheckOutcome.Pass, execution.Command.Elapsed, execution.Command, null, "DocFX site build, runnable C# examples, and link/anchor validation passed.", [])
            : new CheckResult(name, description, CheckOutcome.Fail, execution.Command.Elapsed, execution.Command, null, $"scripts/docs.py failed with exit code {execution.Command.ExitCode}.", ExtractTailDiagnostics(execution));
    }

    private async Task<IReadOnlyList<string>> FindMissingReleaseTagsAsync(
        string repoRoot,
        CancellationToken cancellationToken)
    {
        var releasesPath = Path.Combine(repoRoot, "docs", "releases.json");
        if (!File.Exists(releasesPath))
            return [];

        Dictionary<string, string>? releases;
        try
        {
            releases = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(releasesPath));
        }
        catch
        {
            return [];
        }

        if (releases is null || releases.Count == 0)
            return [];

        if (_hostEnvironment.FindExecutable("git") is null)
            return releases.Keys.Select(v => $"Aion-v{v}").OrderBy(t => t, StringComparer.Ordinal).ToArray();

        var missing = new List<string>();
        foreach (var version in releases.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            var tag = $"Aion-v{version}";
            var probe = await _processRunner.RunAsync(
                "git",
                ["rev-parse", "--verify", "--quiet", $"refs/tags/{tag}"],
                repoRoot,
                cancellationToken);
            if (probe.Command.ExitCode != 0)
                missing.Add(tag);
        }

        return missing;
    }

    public static IReadOnlyList<string> DiscoverLibraryProjects(string repoRoot)
    {
        var srcDir = Path.Combine(repoRoot, "src");
        if (!Directory.Exists(srcDir))
            return [];

        var projects = new List<string>();
        foreach (var subDir in Directory.EnumerateDirectories(srcDir))
        {
            foreach (var csproj in Directory.EnumerateFiles(subDir, "*.csproj", SearchOption.TopDirectoryOnly))
                projects.Add(Path.GetRelativePath(repoRoot, csproj).Replace('\\', '/'));
        }

        projects.Sort(StringComparer.OrdinalIgnoreCase);
        return projects;
    }

    public static IReadOnlyList<string> DiscoverSolutionTestProjects(string repoRoot)
    {
        var slnxPath = Path.Combine(repoRoot, "Aion.slnx");
        if (!File.Exists(slnxPath))
            return [];

        XDocument document;
        try
        {
            document = XDocument.Load(slnxPath);
        }
        catch
        {
            return [];
        }

        var projects = document
            .Descendants("Project")
            .Select(element => element.Attribute("Path")?.Value)
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => path!.Replace('\\', '/'))
            .Where(path => path.StartsWith("tests/", StringComparison.OrdinalIgnoreCase) &&
                           path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(path => Path.GetFileNameWithoutExtension(path), StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return projects;
    }

    private static (List<string> Unexpected, List<string> MatchedKnown) PartitionFailures(
        TrxParseResult parsed,
        IReadOnlyList<string> knownFailurePatterns)
    {
        var entries = parsed.FailedTestEntries ?? parsed.FailedTests.Select(t => new TrxFailedTest(t, null)).ToArray();
        if (knownFailurePatterns.Count == 0)
            return (entries.Select(e => e.DisplayText).ToList(), []);

        var unexpected = new List<string>();
        var matchedKnown = new List<string>();

        foreach (var entry in entries)
        {
            var isKnown = knownFailurePatterns.Any(pattern =>
                !string.IsNullOrWhiteSpace(pattern) &&
                entry.TestName.Contains(pattern, StringComparison.OrdinalIgnoreCase));

            if (isKnown)
                matchedKnown.Add(entry.DisplayText);
            else
                unexpected.Add(entry.DisplayText);
        }

        return (unexpected, matchedKnown);
    }

    public static (CheckOutcome Overall, int ExitCode) ComputeOverallOutcome(IReadOnlyList<CheckResult> checks)
    {
        if (checks.Count == 0)
            return (CheckOutcome.Incomplete, 1);
        if (checks.Any(c => c.Outcome == CheckOutcome.Fail))
            return (CheckOutcome.Fail, 1);
        if (checks.Any(c => c.Outcome == CheckOutcome.Blocked))
            return (CheckOutcome.Blocked, 1);
        if (checks.Any(c => c.Outcome is CheckOutcome.Incomplete or CheckOutcome.Skipped or CheckOutcome.NotRun))
            return (CheckOutcome.Incomplete, 1);
        if (checks.Any(c => c.Outcome == CheckOutcome.Review))
            return (CheckOutcome.Review, 0);
        return (CheckOutcome.Pass, 0);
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
                || (line.Contains("MSB", StringComparison.Ordinal) && line.Contains("error", StringComparison.OrdinalIgnoreCase))
                || (line.Contains("NETSDK", StringComparison.Ordinal) && line.Contains("error", StringComparison.OrdinalIgnoreCase))
                || (line.Contains("NU", StringComparison.Ordinal) && line.Contains("error", StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.Ordinal)
            .Take(MaxDiagnosticLines)
            .ToArray();

        return errors.Length > 0 ? errors : lines.TakeLast(Math.Min(10, lines.Count)).ToArray();
    }

    private static IReadOnlyList<string> ExtractTailDiagnostics(ProcessExecutionResult execution)
    {
        var lines = CombineLines(execution.StdOut, execution.StdErr);
        return lines.TakeLast(Math.Min(MaxDiagnosticLines, lines.Count)).ToArray();
    }

    private static List<string> CombineLines(string stdOut, string stdErr)
    {
        var result = new List<string>();
        foreach (var source in new[] { stdOut, stdErr })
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
            // Best-effort cleanup of per-run directories.
        }
    }
}
