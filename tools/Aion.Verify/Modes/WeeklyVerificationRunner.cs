using System.Diagnostics;
using System.Globalization;
using Aion.Verify.Execution;
using Aion.Verify.Models;
using Aion.Verify.Mutation;
using Aion.Verify.Selection;

namespace Aion.Verify.Modes;

public sealed record WeeklyVerificationRequest(
    string RepositoryRoot,
    string? RotationSlot,
    int FsCheckSamples,
    string? FsCheckSeed,
    IReadOnlyList<string> KnownFailures,
    string? OutputDirectory = null,
    TimeSpan? Timeout = null,
    DateTimeOffset? UtcNowOverride = null);

/// <summary>
/// Runs the advisory weekly verification rotation on the default branch:
/// deterministic ISO-week Core slice selection, isolated clean Release baseline TRX,
/// expanded bounded FsCheck property samples with preserved seed and replay instructions,
/// and isolated Mutato 0.9.15 (+ Stryker.NET 5.2.0 on the generic arithmetic slice)
/// without enforcing any mutation score threshold.
/// </summary>
public sealed class WeeklyVerificationRunner(
    IProcessRunner processRunner,
    IEnvironmentProbe environmentProbe,
    MutatoCheckRunner mutatoRunner,
    StrykerArithmeticCheckRunner strykerRunner)
{
    private const string CoreTestProjectRelativePath = "tests/Aion.Test/Aion.Test.csproj";
    private const string BaselineTrxFileName = "aion-test-baseline.trx";
    private const string FsCheckTrxFileName = "fscheck-property.trx";
    private static readonly TimeSpan DefaultInvocationTimeout = TimeSpan.FromSeconds(180);

    private readonly IProcessRunner _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));
    private readonly IEnvironmentProbe _environmentProbe = environmentProbe ?? throw new ArgumentNullException(nameof(environmentProbe));
    private readonly MutatoCheckRunner _mutatoRunner = mutatoRunner ?? throw new ArgumentNullException(nameof(mutatoRunner));
    private readonly StrykerArithmeticCheckRunner _strykerRunner = strykerRunner ?? throw new ArgumentNullException(nameof(strykerRunner));

    public async Task<VerificationReport> RunAsync(
        WeeklyVerificationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var totalStopwatch = Stopwatch.StartNew();
        var repoRoot = Path.GetFullPath(request.RepositoryRoot);
        var environment = await _environmentProbe.ProbeAsync(repoRoot, cancellationToken);
        var effectiveNow = request.UtcNowOverride ?? environment.StartedAtUtc;

        var checks = new List<CheckResult>();

        // 1. Validate rotation slot and bounded FsCheck configuration before staging.
        if (!WeeklyRotationCatalog.TryResolve(request.RotationSlot, effectiveNow, out var rotation, out var rotationError))
        {
            var invalidSelection = new VerificationSelection(
                Mode: "weekly",
                ProjectPath: CoreTestProjectRelativePath,
                Filter: FsCheckHelper.StorageHistoryPropertyFilter,
                Reason: rotationError,
                RotationSlot: request.RotationSlot,
                RotationWeek: $"{ISOWeek.GetYear(effectiveNow.UtcDateTime):D4}-W{ISOWeek.GetWeekOfYear(effectiveNow.UtcDateTime):D2}");

            checks.Add(new CheckResult(
                Name: "selection",
                Description: "Weekly verification rotation slot resolution",
                Outcome: CheckOutcome.Incomplete,
                Elapsed: TimeSpan.Zero,
                Command: null,
                Counts: null,
                Summary: rotationError,
                Details:
                [
                    "Omit --rotation-slot for automatic ISO-week rotation, or pass one of: 0=storage-window, 1=storage-arithmetic, 2=aggregation-geometry, 3=series-generation."
                ],
                SelectionReason: "Weekly verification requires a documented Core rotation slot."));

            totalStopwatch.Stop();
            var (invalidOutcome, invalidExit) = AdvisoryMutationRunner.ComputeAdvisoryOutcome(checks);
            return new VerificationReport(environment, invalidSelection, checks, invalidOutcome, totalStopwatch.Elapsed, invalidExit);
        }

        var slot = rotation!.Slot;
        var sampleCount = request.FsCheckSamples;
        if (sampleCount < FsCheckHelper.MinSampleCount || sampleCount > FsCheckHelper.MaxSampleCount)
        {
            var sampleError = $"FsCheck sample count must be between {FsCheckHelper.MinSampleCount} and {FsCheckHelper.MaxSampleCount}, got {sampleCount}.";
            var badSampleSelection = new VerificationSelection(
                Mode: "weekly",
                ProjectPath: CoreTestProjectRelativePath,
                Filter: FsCheckHelper.StorageHistoryPropertyFilter,
                Reason: sampleError,
                ExplicitTargets: slot.MutatoTargets,
                RotationSlot: slot.Name,
                RotationWeek: rotation.IsoWeekLabel);

            checks.Add(new CheckResult(
                Name: "selection",
                Description: "Weekly FsCheck sample budget validation",
                Outcome: CheckOutcome.Incomplete,
                Elapsed: TimeSpan.Zero,
                Command: null,
                Counts: null,
                Summary: sampleError,
                Details: [],
                SelectionReason: "Weekly property runs enforce a bounded FsCheck sample count."));

            totalStopwatch.Stop();
            var (badOutcome, badExit) = AdvisoryMutationRunner.ComputeAdvisoryOutcome(checks);
            return new VerificationReport(environment, badSampleSelection, checks, badOutcome, totalStopwatch.Elapsed, badExit);
        }

        string runSeed;
        if (!string.IsNullOrWhiteSpace(request.FsCheckSeed))
        {
            if (!FsCheckHelper.TryNormalizeSeed(request.FsCheckSeed, out var normalizedSeed, out var seedError))
            {
                var badSeedSelection = new VerificationSelection(
                    Mode: "weekly",
                    ProjectPath: CoreTestProjectRelativePath,
                    Filter: FsCheckHelper.StorageHistoryPropertyFilter,
                    Reason: seedError,
                    ExplicitTargets: slot.MutatoTargets,
                    RotationSlot: slot.Name,
                    RotationWeek: rotation.IsoWeekLabel);

                checks.Add(new CheckResult(
                    Name: "selection",
                    Description: "Weekly FsCheck replay seed validation",
                    Outcome: CheckOutcome.Incomplete,
                    Elapsed: TimeSpan.Zero,
                    Command: null,
                    Counts: null,
                    Summary: seedError,
                    Details: [],
                    SelectionReason: "Weekly property runs require a valid '<seed>,<gamma>' or '<seed>,<gamma>,<size>' seed when supplied."));

                totalStopwatch.Stop();
                var (seedOutcome, seedExit) = AdvisoryMutationRunner.ComputeAdvisoryOutcome(checks);
                return new VerificationReport(environment, badSeedSelection, checks, seedOutcome, totalStopwatch.Elapsed, seedExit);
            }

            runSeed = normalizedSeed!;
        }
        else
        {
            runSeed = FsCheckHelper.GenerateRandomSeed();
        }

        var overrideNote = rotation.WasExplicitOverride
            ? $"explicit override (--rotation-slot {slot.Name})"
            : $"automatic ISO week {rotation.IsoWeekLabel} (slot {slot.Index}/{WeeklyRotationCatalog.Slots.Count - 1})";
        var selectionReason =
            $"Weekly advisory rotation '{slot.Name}' ({overrideNote}): {slot.Description} " +
            $"Expanded FsCheck samples={sampleCount} (seed={runSeed}).";

        var selectedChecks = new List<SelectedCheckReason>
        {
            new("baseline:build", "Isolated clean Release build for tests/Aion.Test/Aion.Test.csproj.", [slot.Name]),
            new("baseline:Aion.Test", "Isolated clean Release TRX baseline for mutation discovery parity.", [slot.Name]),
            new("properties:fscheck", $"Expanded bounded FsCheck storage history properties ({sampleCount} pairs, seed={runSeed}).", [slot.Name]),
            new("mutation:mutato", $"Isolated Mutato 0.9.15 rotation slice '{slot.Name}'.", slot.MutatoTargets),
            new("mutation:stryker", slot.RunsStryker
                ? "Isolated Stryker.NET 5.2.0 generic INumber<T> arithmetic cross-check for 'storage-arithmetic' slot."
                : $"Not in scope for weekly slot '{slot.Name}' (runs in 'storage-arithmetic').", slot.StrykerTargets)
        };

        var selection = new VerificationSelection(
            Mode: "weekly",
            ProjectPath: CoreTestProjectRelativePath,
            Filter: FsCheckHelper.StorageHistoryPropertyFilter,
            Reason: selectionReason,
            ExplicitTargets: slot.MutatoTargets,
            SelectedChecks: selectedChecks,
            Broadened: false,
            RotationSlot: slot.Name,
            RotationWeek: rotation.IsoWeekLabel);

        // 2. Provision retained artifact directories and run isolated clean Release baseline + expanded FsCheck.
        var runId = $"{effectiveNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..8]}";
        var outputRoot = string.IsNullOrWhiteSpace(request.OutputDirectory)
            ? Path.Combine(repoRoot, "artifacts", "weekly-verification", runId)
            : Path.IsPathRooted(request.OutputDirectory)
                ? Path.GetFullPath(request.OutputDirectory)
                : Path.GetFullPath(Path.Combine(repoRoot, request.OutputDirectory));

        var baselineDir = Path.Combine(outputRoot, "baseline");
        var fscheckDir = Path.Combine(outputRoot, "fscheck");
        var mutatoDir = Path.Combine(outputRoot, "mutato");
        var strykerDir = Path.Combine(outputRoot, "stryker");
        Directory.CreateDirectory(baselineDir);
        Directory.CreateDirectory(fscheckDir);

        var effectiveTimeout = request.Timeout is { TotalMilliseconds: > 0 } customTimeout
            ? customTimeout
            : DefaultInvocationTimeout;

        var (buildCheck, baselineTestCheck, fscheckCheck, baselineTrx, canRunMutation) = await RunIsolatedBaselineAndPropertiesAsync(
            repoRoot,
            baselineDir,
            fscheckDir,
            runId,
            slot.Name,
            sampleCount,
            runSeed,
            request.KnownFailures,
            effectiveTimeout,
            cancellationToken);

        checks.Add(buildCheck);
        checks.Add(baselineTestCheck);
        checks.Add(fscheckCheck);

        if (!canRunMutation)
        {
            var reason = buildCheck.Outcome != CheckOutcome.Pass
                ? "Isolated clean Release baseline build failed; weekly mutation cannot run without a clean baseline."
                : baselineTestCheck.Outcome == CheckOutcome.Fail
                    ? "Isolated clean Release baseline tests failed; fix ordinary test failures before relying on mutation results."
                    : "Isolated clean Release TRX baseline was missing or unparseable; discovery parity cannot be verified.";

            checks.Add(CreateIncompleteCheck(
                "mutation:mutato",
                $"Advisory Mutato 0.9.15 weekly rotation check ({slot.Name})",
                reason,
                selectionReason));

            checks.Add(slot.RunsStryker
                ? CreateIncompleteCheck(
                    "mutation:stryker",
                    "Advisory Stryker.NET 5.2.0 generic arithmetic cross-check",
                    reason,
                    selectionReason)
                : CreateNotRunCheck(
                    "mutation:stryker",
                    "Advisory Stryker.NET 5.2.0 generic arithmetic cross-check",
                    $"Weekly rotation slot '{slot.Name}' does not target generic INumber<T> arithmetic operators; Stryker.NET runs in 'storage-arithmetic'.",
                    selectionReason));

            totalStopwatch.Stop();
            var (failedOutcome, failedExit) = AdvisoryMutationRunner.ComputeAdvisoryOutcome(checks);
            return new VerificationReport(environment, selection, checks, failedOutcome, totalStopwatch.Elapsed, failedExit);
        }

        // 3. Run isolated Mutato 0.9.15 on the active rotation slot's Core targets.
        Directory.CreateDirectory(mutatoDir);
        var mutatoCheck = await _mutatoRunner.RunMutatoAsync(
            new MutationCheckRequest(
                RepositoryRoot: repoRoot,
                ChangedProductionFiles: slot.MutatoTargets,
                ExplicitTargets: slot.MutatoTargets,
                CoreChanged: true,
                GenericArithmeticChanged: slot.RunsStryker,
                TestOnlyChanges: false,
                CleanCoreTestBaseline: baselineTrx,
                KnownFailures: request.KnownFailures,
                OutputDirectory: mutatoDir,
                Timeout: effectiveTimeout,
                IsAdvisoryFullMode: false,
                ChangedLinesByFile: null,
                IsFullMode: false,
                BuildPassed: true),
            cancellationToken);
        checks.Add(mutatoCheck);

        // 4. Run isolated Stryker.NET 5.2.0 when the active rotation slot targets generic arithmetic.
        if (slot.RunsStryker)
        {
            Directory.CreateDirectory(strykerDir);
            var strykerCheck = await _strykerRunner.RunAsync(
                new StrykerArithmeticRequest(
                    RepositoryRoot: repoRoot,
                    CandidatePaths: slot.StrykerTargets,
                    IncludeAllOperators: false,
                    SelectionReason: $"Weekly rotation slot '{slot.Name}' cross-checks generic INumber<T> scalar/vector arithmetic operators with Stryker.NET 5.2.0.",
                    OutputDirectory: strykerDir,
                    Timeout: effectiveTimeout),
                cancellationToken);
            checks.Add(strykerCheck);
        }
        else
        {
            checks.Add(CreateNotRunCheck(
                "mutation:stryker",
                "Advisory Stryker.NET 5.2.0 generic arithmetic cross-check",
                $"Weekly rotation slot '{slot.Name}' does not target generic INumber<T> arithmetic operators; Stryker.NET runs in 'storage-arithmetic'.",
                selectionReason));
        }

        totalStopwatch.Stop();
        var (overallOutcome, exitCode) = AdvisoryMutationRunner.ComputeAdvisoryOutcome(checks);
        return new VerificationReport(
            Environment: environment,
            Selection: selection,
            Checks: checks,
            OverallOutcome: overallOutcome,
            TotalElapsed: totalStopwatch.Elapsed,
            ExitCode: exitCode);
    }

    private async Task<(CheckResult BuildCheck, CheckResult BaselineTestCheck, CheckResult FsCheckCheck, TrxParseResult? BaselineTrx, bool CanRunMutation)>
        RunIsolatedBaselineAndPropertiesAsync(
            string repoRoot,
            string baselineDir,
            string fscheckDir,
            string runId,
            string rotationSlotName,
            int sampleCount,
            string runSeed,
            IReadOnlyList<string> knownFailures,
            TimeSpan effectiveTimeout,
            CancellationToken cancellationToken)
    {
        var stageDir = Path.Combine(repoRoot, "artifacts", "verify-mutation-stage", $"weekly-{runId}");
        var buildLogPath = Path.Combine(baselineDir, "build.log");
        var testLogPath = Path.Combine(baselineDir, "test.log");
        var baselineTrxPath = Path.Combine(baselineDir, BaselineTrxFileName);
        var defaultReplayCommands = FsCheckHelper.BuildReplayCommands(rotationSlotName, sampleCount, runSeed, failingStepSeed: null);

        Directory.CreateDirectory(stageDir);
        try
        {
            PrepareIsolatedCoreWorkspace(repoRoot, stageDir);

            // Step A: Fresh isolated Release build.
            var buildArgs = new[]
            {
                "build",
                CoreTestProjectRelativePath,
                "-c", "Release",
                "-p:TreatWarningsAsErrors=true",
                "-p:WarningsNotAsErrors=CS1591"
            };
            var buildExec = await _processRunner.RunAsync("dotnet", buildArgs, stageDir, cancellationToken);
            await File.WriteAllTextAsync(buildLogPath, FormatProcessLog(buildExec), CancellationToken.None);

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
                    SelectionReason: "Fresh isolated Release build required before weekly baseline, property, and mutation checks.");

                var skippedBaseline = CreateIncompleteCheck(
                    "baseline:Aion.Test",
                    "Isolated clean Release VSTest TRX baseline for tests/Aion.Test/Aion.Test.csproj",
                    "Clean Release baseline test run could not execute because isolated build failed.",
                    "Clean TRX baseline required for mutation discovery parity.",
                    [$"Build log: {buildLogPath}"]);

                var skippedFsCheck = new CheckResult(
                    Name: "properties:fscheck",
                    Description: $"Expanded bounded FsCheck storage history properties ({sampleCount} pairs)",
                    Outcome: CheckOutcome.Incomplete,
                    Elapsed: TimeSpan.Zero,
                    Command: null,
                    Counts: null,
                    Summary: "Expanded FsCheck property check could not execute because isolated build failed.",
                    Details: [$"Build log: {buildLogPath}"],
                    SelectionReason: "Weekly rotation runs expanded bounded FsCheck property samples against the clean isolated Release build.",
                    PropertyCheck: new PropertyCheckData(
                        Framework: "FsCheck",
                        PropertyFilter: FsCheckHelper.StorageHistoryPropertyFilter,
                        SampleCount: sampleCount,
                        RunSeed: runSeed,
                        FailingStepSeed: null,
                        TestsBeforeFailure: null,
                        Shrinks: null,
                        MinimizedCounterexample: null,
                        ReplayCommands: defaultReplayCommands,
                        TrxPath: null,
                        LogPath: null));

                return (failedBuild, skippedBaseline, skippedFsCheck, null, false);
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
                SelectionReason: "Fresh isolated Release build required before weekly baseline, property, and mutation checks.");

            // Step B: Clean Release TRX baseline for discovery parity.
            var baselineArgs = new[]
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
            var baselineExec = await _processRunner.RunAsync("dotnet", baselineArgs, stageDir, cancellationToken);
            await File.WriteAllTextAsync(testLogPath, FormatProcessLog(baselineExec), CancellationToken.None);

            var (baselineCheck, baselineTrx, canRunMutation) = EvaluateBaselineTrx(
                baselineExec,
                baselineTrxPath,
                testLogPath,
                knownFailures);

            // Step C: Expanded bounded FsCheck property check with explicit/preserved seed.
            var fscheckCheck = await RunExpandedFsCheckAsync(
                stageDir,
                fscheckDir,
                rotationSlotName,
                sampleCount,
                runSeed,
                effectiveTimeout,
                cancellationToken);

            return (buildCheck, baselineCheck, fscheckCheck, baselineTrx, canRunMutation);
        }
        finally
        {
            TryDeleteDirectory(stageDir);
        }
    }

    private async Task<CheckResult> RunExpandedFsCheckAsync(
        string stageDir,
        string fscheckDir,
        string rotationSlotName,
        int sampleCount,
        string runSeed,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var fscheckLogPath = Path.Combine(fscheckDir, "fscheck-property.log");
        var fscheckTrxPath = Path.Combine(fscheckDir, FsCheckTrxFileName);
        var defaultReplay = FsCheckHelper.BuildReplayCommands(rotationSlotName, sampleCount, runSeed, failingStepSeed: null);
        var description = $"Expanded bounded FsCheck storage history properties ({sampleCount} pairs, {sampleCount * 9} profile-pair replays)";
        var selectionReason = $"Weekly advisory rotation runs expanded bounded FsCheck property samples (samples={sampleCount}, seed={runSeed}).";

        var testArgs = new[]
        {
            "test",
            CoreTestProjectRelativePath,
            "-c", "Release",
            "--no-build",
            "-m:1",
            "--filter", FsCheckHelper.StorageHistoryPropertyFilter,
            "-e", $"AION_FSCHECK_MAX_TEST={sampleCount.ToString(CultureInfo.InvariantCulture)}",
            "-e", $"AION_FSCHECK_REPLAY={runSeed}",
            "--results-directory", fscheckDir,
            "--logger", $"trx;LogFileName={FsCheckTrxFileName}",
            "--",
            "RunConfiguration.TreatNoTestsAsError=true"
        };

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);
        var stopwatch = Stopwatch.StartNew();

        ProcessExecutionResult testExec;
        try
        {
            testExec = await _processRunner.RunAsync("dotnet", testArgs, stageDir, timeoutCts.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            stopwatch.Stop();
            await File.WriteAllTextAsync(
                fscheckLogPath,
                $"Command: dotnet {string.Join(' ', testArgs)}\nTimed out after {timeout.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture)}s (samples={sampleCount}, seed={runSeed}).\n",
                CancellationToken.None);

            return new CheckResult(
                Name: "properties:fscheck",
                Description: description,
                Outcome: CheckOutcome.Incomplete,
                Elapsed: stopwatch.Elapsed,
                Command: new CommandRecord("dotnet", testArgs, stageDir, -1, stopwatch.Elapsed),
                Counts: null,
                Summary: $"Expanded FsCheck property check timed out after {timeout.TotalSeconds.ToString("F0", CultureInfo.InvariantCulture)}s (tool/budget limit; not a confirmed behavioral regression).",
                Details:
                [
                    $"Log: {fscheckLogPath}",
                    $"Seed: {runSeed} (samples={sampleCount})",
                    $"Replay: {defaultReplay[0]}"
                ],
                SelectionReason: selectionReason,
                PropertyCheck: new PropertyCheckData(
                    Framework: "FsCheck",
                    PropertyFilter: FsCheckHelper.StorageHistoryPropertyFilter,
                    SampleCount: sampleCount,
                    RunSeed: runSeed,
                    FailingStepSeed: null,
                    TestsBeforeFailure: null,
                    Shrinks: null,
                    MinimizedCounterexample: null,
                    ReplayCommands: defaultReplay,
                    TrxPath: null,
                    LogPath: fscheckLogPath));
        }

        stopwatch.Stop();
        await File.WriteAllTextAsync(fscheckLogPath, FormatProcessLog(testExec), CancellationToken.None);

        if (!File.Exists(fscheckTrxPath))
        {
            return new CheckResult(
                Name: "properties:fscheck",
                Description: description,
                Outcome: CheckOutcome.Incomplete,
                Elapsed: testExec.Command.Elapsed,
                Command: testExec.Command,
                Counts: null,
                Summary: $"Expanded FsCheck TRX report was not produced (exit {testExec.Command.ExitCode}); execution incomplete.",
                Details:
                [
                    $"Log: {fscheckLogPath}",
                    $"Seed: {runSeed} (samples={sampleCount})",
                    .. ExtractTailLines(testExec.StdOut, testExec.StdErr, 6)
                ],
                SelectionReason: selectionReason,
                PropertyCheck: new PropertyCheckData(
                    Framework: "FsCheck",
                    PropertyFilter: FsCheckHelper.StorageHistoryPropertyFilter,
                    SampleCount: sampleCount,
                    RunSeed: runSeed,
                    FailingStepSeed: null,
                    TestsBeforeFailure: null,
                    Shrinks: null,
                    MinimizedCounterexample: null,
                    ReplayCommands: defaultReplay,
                    TrxPath: null,
                    LogPath: fscheckLogPath));
        }

        string trxXml;
        TrxParseResult parsedTrx;
        try
        {
            trxXml = await File.ReadAllTextAsync(fscheckTrxPath, CancellationToken.None);
            parsedTrx = TrxReportParser.ParseXml(trxXml);
        }
        catch (Exception ex)
        {
            return new CheckResult(
                Name: "properties:fscheck",
                Description: description,
                Outcome: CheckOutcome.Incomplete,
                Elapsed: testExec.Command.Elapsed,
                Command: testExec.Command,
                Counts: null,
                Summary: $"Expanded FsCheck TRX report could not be parsed: {ex.Message}",
                Details:
                [
                    $"TRX: {fscheckTrxPath}",
                    $"Log: {fscheckLogPath}",
                    $"Seed: {runSeed} (samples={sampleCount})"
                ],
                SelectionReason: selectionReason,
                PropertyCheck: new PropertyCheckData(
                    Framework: "FsCheck",
                    PropertyFilter: FsCheckHelper.StorageHistoryPropertyFilter,
                    SampleCount: sampleCount,
                    RunSeed: runSeed,
                    FailingStepSeed: null,
                    TestsBeforeFailure: null,
                    Shrinks: null,
                    MinimizedCounterexample: null,
                    ReplayCommands: defaultReplay,
                    TrxPath: fscheckTrxPath,
                    LogPath: fscheckLogPath));
        }

        if (parsedTrx.Counts.Discovered == 0)
        {
            return new CheckResult(
                Name: "properties:fscheck",
                Description: description,
                Outcome: CheckOutcome.Incomplete,
                Elapsed: testExec.Command.Elapsed,
                Command: testExec.Command,
                Counts: parsedTrx.Counts,
                Summary: "Expanded FsCheck run discovered 0 tests; verify StorageHistoryPropertyTest filter.",
                Details:
                [
                    $"TRX: {fscheckTrxPath}",
                    $"Log: {fscheckLogPath}",
                    $"Seed: {runSeed} (samples={sampleCount})"
                ],
                SelectionReason: selectionReason,
                PropertyCheck: new PropertyCheckData(
                    Framework: "FsCheck",
                    PropertyFilter: FsCheckHelper.StorageHistoryPropertyFilter,
                    SampleCount: sampleCount,
                    RunSeed: runSeed,
                    FailingStepSeed: null,
                    TestsBeforeFailure: null,
                    Shrinks: null,
                    MinimizedCounterexample: null,
                    ReplayCommands: defaultReplay,
                    TrxPath: fscheckTrxPath,
                    LogPath: fscheckLogPath));
        }

        if (parsedTrx.Counts.Failed > 0 || testExec.Command.ExitCode != 0)
        {
            var failure = FsCheckHelper.ExtractFailureDetails(trxXml, testExec.StdOut, testExec.StdErr);
            var effectiveRunSeed = failure?.ReportedRunSeed ?? runSeed;
            var replayCommands = FsCheckHelper.BuildReplayCommands(
                rotationSlotName,
                sampleCount,
                effectiveRunSeed,
                failure?.FailingStepSeed);

            var details = new List<string>
            {
                $"TRX: {fscheckTrxPath}",
                $"Log: {fscheckLogPath}",
                $"Seed: {effectiveRunSeed} (samples={sampleCount})"
            };

            if (!string.IsNullOrWhiteSpace(failure?.FailingStepSeed))
                details.Add($"Failing-step seed: {failure.FailingStepSeed}");
            if (!string.IsNullOrWhiteSpace(failure?.MinimizedCounterexample))
                details.Add($"Minimized counterexample: {failure.MinimizedCounterexample}");
            foreach (var failedTest in parsedTrx.FailedTests.Take(5))
                details.Add($"Failed: {failedTest}");
            details.Add($"Replay: {replayCommands[0]}");

            var shrinkNote = failure?.TestsBeforeFailure is int testsBefore
                ? failure.Shrinks is int shrinkCount
                    ? $" falsified after {testsBefore} test(s) ({shrinkCount} shrink(s))"
                    : $" falsified after {testsBefore} test(s)"
                : string.Empty;

            return new CheckResult(
                Name: "properties:fscheck",
                Description: description,
                Outcome: CheckOutcome.Fail,
                Elapsed: testExec.Command.Elapsed,
                Command: testExec.Command,
                Counts: parsedTrx.Counts,
                Summary: $"Expanded FsCheck regression{shrinkNote} ({parsedTrx.Counts.Failed} failed, {parsedTrx.Counts.Passed}/{parsedTrx.Counts.Discovered} passed; samples={sampleCount}, seed={effectiveRunSeed}).",
                Details: details,
                SelectionReason: selectionReason,
                PropertyCheck: new PropertyCheckData(
                    Framework: "FsCheck",
                    PropertyFilter: FsCheckHelper.StorageHistoryPropertyFilter,
                    SampleCount: sampleCount,
                    RunSeed: effectiveRunSeed,
                    FailingStepSeed: failure?.FailingStepSeed,
                    TestsBeforeFailure: failure?.TestsBeforeFailure,
                    Shrinks: failure?.Shrinks,
                    MinimizedCounterexample: failure?.MinimizedCounterexample,
                    ReplayCommands: replayCommands,
                    TrxPath: fscheckTrxPath,
                    LogPath: fscheckLogPath));
        }

        return new CheckResult(
            Name: "properties:fscheck",
            Description: description,
            Outcome: CheckOutcome.Pass,
            Elapsed: testExec.Command.Elapsed,
            Command: testExec.Command,
            Counts: parsedTrx.Counts,
            Summary: $"Expanded FsCheck passed ({parsedTrx.Counts.Passed}/{parsedTrx.Counts.Discovered} cases; samples={sampleCount}, seed={runSeed}).",
            Details:
            [
                $"TRX: {fscheckTrxPath}",
                $"Log: {fscheckLogPath}",
                $"Seed: {runSeed} (samples={sampleCount})",
                $"Replay: {defaultReplay[0]}"
            ],
            SelectionReason: selectionReason,
            PropertyCheck: new PropertyCheckData(
                Framework: "FsCheck",
                PropertyFilter: FsCheckHelper.StorageHistoryPropertyFilter,
                SampleCount: sampleCount,
                RunSeed: runSeed,
                FailingStepSeed: null,
                TestsBeforeFailure: null,
                Shrinks: null,
                MinimizedCounterexample: null,
                ReplayCommands: defaultReplay,
                TrxPath: fscheckTrxPath,
                LogPath: fscheckLogPath));
    }

    private static (CheckResult BaselineCheck, TrxParseResult? BaselineTrx, bool CanRunMutation) EvaluateBaselineTrx(
        ProcessExecutionResult testExec,
        string trxPath,
        string testLogPath,
        IReadOnlyList<string> knownFailures)
    {
        if (!File.Exists(trxPath))
        {
            return (
                new CheckResult(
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
                    SelectionReason: "Clean TRX baseline required for mutation discovery parity."),
                null,
                false);
        }

        TrxParseResult parsedTrx;
        try
        {
            parsedTrx = TrxReportParser.ParseFile(trxPath);
        }
        catch (Exception ex)
        {
            return (
                new CheckResult(
                    Name: "baseline:Aion.Test",
                    Description: "Isolated clean Release VSTest TRX baseline for tests/Aion.Test/Aion.Test.csproj",
                    Outcome: CheckOutcome.Incomplete,
                    Elapsed: testExec.Command.Elapsed,
                    Command: testExec.Command,
                    Counts: null,
                    Summary: $"Clean baseline TRX file could not be parsed: {ex.Message}",
                    Details: [$"TRX: {trxPath}", $"Test log: {testLogPath}"],
                    SelectionReason: "Clean TRX baseline required for mutation discovery parity."),
                null,
                false);
        }

        var counts = parsedTrx.Counts;
        if (counts.Discovered == 0)
        {
            return (
                new CheckResult(
                    Name: "baseline:Aion.Test",
                    Description: "Isolated clean Release VSTest TRX baseline for tests/Aion.Test/Aion.Test.csproj",
                    Outcome: CheckOutcome.Incomplete,
                    Elapsed: testExec.Command.Elapsed,
                    Command: testExec.Command,
                    Counts: counts,
                    Summary: "Clean baseline discovered 0 tests; mutation discovery parity cannot be established.",
                    Details: [$"TRX: {trxPath}", $"Test log: {testLogPath}"],
                    SelectionReason: "Clean TRX baseline required for mutation discovery parity."),
                null,
                false);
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

            return (
                new CheckResult(
                    Name: "baseline:Aion.Test",
                    Description: "Isolated clean Release VSTest TRX baseline for tests/Aion.Test/Aion.Test.csproj",
                    Outcome: CheckOutcome.Fail,
                    Elapsed: testExec.Command.Elapsed,
                    Command: testExec.Command,
                    Counts: counts,
                    Summary: $"Clean baseline failed ({counts.Failed} failed, {counts.Passed}/{counts.Discovered} passed).",
                    Details: details,
                    KnownFailures: matchedKnown.Count > 0 ? matchedKnown : null,
                    SelectionReason: "Clean TRX baseline required for mutation discovery parity."),
                parsedTrx,
                false);
        }

        if (matchedKnown.Count > 0)
        {
            return (
                new CheckResult(
                    Name: "baseline:Aion.Test",
                    Description: "Isolated clean Release VSTest TRX baseline for tests/Aion.Test/Aion.Test.csproj",
                    Outcome: CheckOutcome.Fail,
                    Elapsed: testExec.Command.Elapsed,
                    Command: testExec.Command,
                    Counts: counts,
                    Summary: $"Baseline reported {matchedKnown.Count} explicitly allowed known failure(s) ({counts.Passed}/{counts.Discovered} passed); continuing weekly advisory checks with known-failure exclusions.",
                    Details: [$"TRX: {trxPath}", $"Test log: {testLogPath}"],
                    KnownFailures: matchedKnown,
                    SelectionReason: "Clean TRX baseline required for mutation discovery parity."),
                parsedTrx,
                true);
        }

        return (
            new CheckResult(
                Name: "baseline:Aion.Test",
                Description: "Isolated clean Release VSTest TRX baseline for tests/Aion.Test/Aion.Test.csproj",
                Outcome: CheckOutcome.Pass,
                Elapsed: testExec.Command.Elapsed,
                Command: testExec.Command,
                Counts: counts,
                Summary: $"Clean baseline passed ({counts.Passed}/{counts.Discovered} tests).",
                Details: [$"TRX: {trxPath}", $"Test log: {testLogPath}"],
                SelectionReason: "Clean TRX baseline required for mutation discovery parity."),
            parsedTrx,
            true);
    }

    private static CheckResult CreateIncompleteCheck(
        string name,
        string description,
        string summary,
        string selectionReason,
        IReadOnlyList<string>? details = null) =>
        new(
            Name: name,
            Description: description,
            Outcome: CheckOutcome.Incomplete,
            Elapsed: TimeSpan.Zero,
            Command: null,
            Counts: null,
            Summary: summary,
            Details: details ?? [],
            SelectionReason: selectionReason);

    private static CheckResult CreateNotRunCheck(string name, string description, string summary, string selectionReason) =>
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
        $"Command: {result.Command.CommandLine}\nExitCode: {result.Command.ExitCode}\nElapsed: {result.Command.Elapsed.TotalSeconds.ToString("F3", CultureInfo.InvariantCulture)}s\n\n--- STDOUT ---\n{result.StdOut}\n\n--- STDERR ---\n{result.StdErr}\n";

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
            // Best-effort cleanup of disposable staging directory.
        }
    }
}
