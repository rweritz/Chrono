using System.Globalization;
using Aion.Verify.Execution;

namespace Aion.Verify;

public enum ReportOutputFormat
{
    Console,
    Json
}

public sealed record ReportOutputOptions(
    ReportOutputFormat Format = ReportOutputFormat.Console,
    string? JsonPath = null,
    string? SummaryPath = null);

public sealed record FocusedCommandOptions(
    string ProjectPath,
    string Filter,
    string? RepositoryRoot,
    bool Restore);

public sealed record StandardCommandOptions(
    string? BaseRef,
    IReadOnlyList<string> Targets,
    string? RepositoryRoot,
    bool Restore,
    bool VerifyDocPackages,
    IReadOnlyList<string> KnownFailures,
    string? MutationOutputDirectory = null,
    int? MutationTimeoutSeconds = null);

public sealed record FullCommandOptions(
    string? RepositoryRoot,
    bool VerifyDocPackages,
    IReadOnlyList<string> KnownFailures,
    IReadOnlyList<string>? Targets = null,
    string? MutationOutputDirectory = null,
    int? MutationTimeoutSeconds = null);

public sealed record MutationCommandOptions(
    string? BaseRef,
    IReadOnlyList<string> Targets,
    string? RepositoryRoot,
    IReadOnlyList<string> KnownFailures,
    string? MutationOutputDirectory = null,
    int? MutationTimeoutSeconds = null);

public sealed record WeeklyCommandOptions(
    string? RotationSlot,
    int FsCheckSamples,
    string? FsCheckSeed,
    string? RepositoryRoot,
    IReadOnlyList<string> KnownFailures,
    string? MutationOutputDirectory = null,
    int? MutationTimeoutSeconds = null);

public sealed record CliParseResult(
    bool IsHelp,
    FocusedCommandOptions? Focused,
    StandardCommandOptions? Standard,
    FullCommandOptions? Full,
    ReportOutputOptions Output,
    string? Error,
    MutationCommandOptions? Mutation = null,
    WeeklyCommandOptions? Weekly = null)
{
    public static CliParseResult Help() => new(true, null, null, null, new ReportOutputOptions(), null, null, null);
    public static CliParseResult Fail(string error) => new(false, null, null, null, new ReportOutputOptions(), error, null, null);
    public static CliParseResult ForFocused(FocusedCommandOptions options, ReportOutputOptions output) =>
        new(false, options, null, null, output, null, null, null);
    public static CliParseResult ForStandard(StandardCommandOptions options, ReportOutputOptions output) =>
        new(false, null, options, null, output, null, null, null);
    public static CliParseResult ForFull(FullCommandOptions options, ReportOutputOptions output) =>
        new(false, null, null, options, output, null, null, null);
    public static CliParseResult ForMutation(MutationCommandOptions options, ReportOutputOptions output) =>
        new(false, null, null, null, output, null, options, null);
    public static CliParseResult ForWeekly(WeeklyCommandOptions options, ReportOutputOptions output) =>
        new(false, null, null, null, output, null, null, options);
}

public static class CliOptions
{
    public static CliParseResult Parse(string[] args)
    {
        if (args.Length == 0)
            return CliParseResult.Fail("Missing mode. Available modes: focused, standard, full, mutation, weekly. Run with --help for usage.");

        if (args.Any(IsHelpFlag))
            return CliParseResult.Help();

        var mode = args[0];
        if (mode.Equals("focused", StringComparison.OrdinalIgnoreCase))
            return ParseFocused(args.AsSpan(1));

        if (mode.Equals("standard", StringComparison.OrdinalIgnoreCase))
            return ParseStandard(args.AsSpan(1));

        if (mode.Equals("full", StringComparison.OrdinalIgnoreCase))
            return ParseFull(args.AsSpan(1));

        if (mode.Equals("mutation", StringComparison.OrdinalIgnoreCase))
            return ParseMutation(args.AsSpan(1));

        if (mode.Equals("weekly", StringComparison.OrdinalIgnoreCase))
            return ParseWeekly(args.AsSpan(1));

        return CliParseResult.Fail($"Unknown mode '{mode}'. Available modes: focused, standard, full, mutation, weekly.");
    }

    public static string UsageText => """
        Aion.Verify - behavior-driven verification runner for Aion

        Usage:
          dotnet run --project tools/Aion.Verify -- focused --project <path> --filter <expr> [options]
          dotnet run --project tools/Aion.Verify -- standard [options]
          dotnet run --project tools/Aion.Verify -- full [options]
          dotnet run --project tools/Aion.Verify -- mutation [options]
          dotnet run --project tools/Aion.Verify -- weekly [options]

        Available modes:
          focused    Run a fresh incremental Release build and filtered VSTest run for one test project.
          standard   Diff-aware verification for changed files, dependent packages, parity, and scoped checks.
          full       Reproduce the complete CI verification locally, independent of the git diff.
          mutation   Advisory scoped mutation testing (Mutato 0.9.15 + Stryker.NET 5.2.0) against an isolated clean Release baseline.
          weekly     Advisory rotated weekly Core verification with expanded bounded FsCheck samples and isolated mutation cross-checks.

        Common output options (all modes):
          --format <console|json>   Optional. Primary stdout report format (default: console).
          --json <path|->           Optional. Write matching JSON report to <path>, or '-' to write JSON to stdout.
          --summary <path>          Optional. Write a readable Markdown summary (suitable for $GITHUB_STEP_SUMMARY) to <path>.
          --repo <path>             Optional. Repository root path (defaults to discovering Aion.slnx or .git upward).
          -h, --help                Show this help text.

        Focused options:
          --project <path>   Required. Path to the target test .csproj (relative to repo root or absolute).
          --filter <expr>    Required. Explicit VSTest filter expression (e.g. FullyQualifiedName~LeanReferenceTest).
          --restore          Optional. Allow NuGet restore during build (default uses --no-restore for offline runs).
          --no-restore       Optional. Explicitly pass --no-restore during build (default).

        Standard options:
          --base <ref>                  Optional. Base Git ref for merge-base discovery (default: auto-detect origin/main, then main).
          --target <path[:start-end]>   Optional, repeatable. Explicit production target path (or file:start-end) for test-only edits or scoped mutation.
          --restore                     Optional. Allow NuGet restore during build (automatically enabled when packaging/props change).
          --no-restore                  Optional. Explicitly pass --no-restore during build unless packaging/props require restore.
          --verify-doc-packages         Optional. Pass --verify-packages to scripts/docs.py when docs are selected.
          --known-failure <name>        Optional, repeatable. Distinguish matching pre-existing test failure names without treating them as passes.
          --mutation-output <dir>       Optional. Directory for retained mutation logs, JSON, and HTML reports.
          --mutation-timeout <seconds>  Optional. Per-invocation mutation tool timeout in seconds (default: 180).

        Full options:
          --target <path[:start-end]>   Optional, repeatable. Explicit Core production target(s) for advisory Mutato check.
          --verify-doc-packages         Optional. Pass --verify-packages to scripts/docs.py (queries NuGet for tagged versions).
          --known-failure <name>        Optional, repeatable. Distinguish matching pre-existing test failure names without treating them as passes.
          --mutation-output <dir>       Optional. Directory for retained advisory mutation logs, JSON, and HTML reports.
          --mutation-timeout <seconds>  Optional. Per-invocation mutation tool timeout in seconds (default: 180).

        Mutation options:
          --base <ref>                  Optional. Base Git ref for merge-base verification (default: auto-detect origin/main, then main).
          --target <path[:spec]>        Optional, repeatable. Explicit Core production target (path, path:start-end, or path:OperatorName).
          --known-failure <name>        Optional, repeatable. Distinguish matching pre-existing test failure names without treating them as passes.
          --mutation-output <dir>       Optional. Unified artifact directory for baseline TRX/logs and Mutato/Stryker logs, JSON, and HTML reports.
          --mutation-timeout <seconds>  Optional. Per-invocation mutation tool timeout in seconds (default: 180).

        Weekly options:
          --rotation-slot <name|index>  Optional. Override ISO-week rotation slot (0=storage-window, 1=storage-arithmetic, 2=aggregation-geometry, 3=series-generation).
          --fscheck-samples <count>     Optional. Expanded bounded FsCheck history-pair sample count (default: 500, range: 1..10000).
          --fscheck-seed <seed,gamma>   Optional. Replay seed '<seed>,<gamma>' or '<seed>,<gamma>,<size>' for deterministic FsCheck runs.
          --known-failure <name>        Optional, repeatable. Distinguish matching pre-existing test failure names without treating them as passes.
          --mutation-output <dir>       Optional. Unified artifact directory for baseline TRX/logs, FsCheck TRX/logs, and Mutato/Stryker reports.
          --mutation-timeout <seconds>  Optional. Per-invocation tool timeout in seconds (default: 180).
        """;

    private static CliParseResult ParseStandard(ReadOnlySpan<string> args)
    {
        string? baseRef = null;
        var targets = new List<string>();
        string? repoRoot = null;
        var restore = false;
        var verifyDocPackages = false;
        var knownFailures = new List<string>();
        string? mutationOutputDir = null;
        int? mutationTimeoutSeconds = null;
        var outputFormat = ReportOutputFormat.Console;
        var explicitFormat = false;
        string? jsonPath = null;
        string? summaryPath = null;

        for (var i = 0; i < args.Length; i++)
        {
            var token = args[i];
            if (TryReadOutputOption(token, args, ref i, ref outputFormat, ref explicitFormat, ref jsonPath, ref summaryPath, out var outputError))
            {
                if (outputError is not null)
                    return CliParseResult.Fail(outputError);
                continue;
            }

            if (TryReadMutationOption(token, args, ref i, ref mutationOutputDir, ref mutationTimeoutSeconds, out var mutationError))
            {
                if (mutationError is not null)
                    return CliParseResult.Fail(mutationError);
                continue;
            }

            if (TryReadOptionValue(token, args, ref i, "--base", out var baseValue, out var baseError))
            {
                if (baseError is not null)
                    return CliParseResult.Fail(baseError);
                if (string.IsNullOrWhiteSpace(baseValue))
                    return CliParseResult.Fail("Option '--base' requires a non-empty Git ref.");
                baseRef = baseValue.Trim();
                continue;
            }

            if (TryReadOptionValue(token, args, ref i, "--target", out var targetValue, out var targetError))
            {
                if (targetError is not null)
                    return CliParseResult.Fail(targetError);
                if (string.IsNullOrWhiteSpace(targetValue))
                    return CliParseResult.Fail("Option '--target' requires a non-empty production path.");
                targets.Add(targetValue.Trim());
                continue;
            }

            if (TryReadOptionValue(token, args, ref i, "--repo", out var repoValue, out var repoError))
            {
                if (repoError is not null)
                    return CliParseResult.Fail(repoError);
                repoRoot = repoValue;
                continue;
            }

            if (TryReadOptionValue(token, args, ref i, "--known-failure", out var knownValue, out var knownError))
            {
                if (knownError is not null)
                    return CliParseResult.Fail(knownError);
                if (string.IsNullOrWhiteSpace(knownValue))
                    return CliParseResult.Fail("Option '--known-failure' requires a non-empty test name or pattern.");
                knownFailures.Add(knownValue.Trim());
                continue;
            }

            if (token.Equals("--restore", StringComparison.OrdinalIgnoreCase))
            {
                restore = true;
                continue;
            }

            if (token.Equals("--no-restore", StringComparison.OrdinalIgnoreCase))
            {
                restore = false;
                continue;
            }

            if (token.Equals("--verify-doc-packages", StringComparison.OrdinalIgnoreCase))
            {
                verifyDocPackages = true;
                continue;
            }

            return CliParseResult.Fail($"Unknown option '{token}' for mode 'standard'. Run with --help for usage.");
        }

        if (!explicitFormat && string.Equals(jsonPath, "-", StringComparison.Ordinal))
            outputFormat = ReportOutputFormat.Json;

        return CliParseResult.ForStandard(
            new StandardCommandOptions(
                BaseRef: baseRef,
                Targets: targets,
                RepositoryRoot: string.IsNullOrWhiteSpace(repoRoot) ? null : repoRoot.Trim(),
                Restore: restore,
                VerifyDocPackages: verifyDocPackages,
                KnownFailures: knownFailures,
                MutationOutputDirectory: mutationOutputDir,
                MutationTimeoutSeconds: mutationTimeoutSeconds),
            new ReportOutputOptions(outputFormat, jsonPath, summaryPath));
    }

    private static CliParseResult ParseFull(ReadOnlySpan<string> args)
    {
        string? repoRoot = null;
        var verifyDocPackages = false;
        var knownFailures = new List<string>();
        var targets = new List<string>();
        string? mutationOutputDir = null;
        int? mutationTimeoutSeconds = null;
        var outputFormat = ReportOutputFormat.Console;
        var explicitFormat = false;
        string? jsonPath = null;
        string? summaryPath = null;

        for (var i = 0; i < args.Length; i++)
        {
            var token = args[i];
            if (TryReadOutputOption(token, args, ref i, ref outputFormat, ref explicitFormat, ref jsonPath, ref summaryPath, out var outputError))
            {
                if (outputError is not null)
                    return CliParseResult.Fail(outputError);
                continue;
            }

            if (TryReadMutationOption(token, args, ref i, ref mutationOutputDir, ref mutationTimeoutSeconds, out var mutationError))
            {
                if (mutationError is not null)
                    return CliParseResult.Fail(mutationError);
                continue;
            }

            if (TryReadOptionValue(token, args, ref i, "--target", out var targetValue, out var targetError))
            {
                if (targetError is not null)
                    return CliParseResult.Fail(targetError);
                if (string.IsNullOrWhiteSpace(targetValue))
                    return CliParseResult.Fail("Option '--target' requires a non-empty production path.");
                targets.Add(targetValue.Trim());
                continue;
            }

            if (TryReadOptionValue(token, args, ref i, "--repo", out var repoValue, out var repoError))
            {
                if (repoError is not null)
                    return CliParseResult.Fail(repoError);
                repoRoot = repoValue;
                continue;
            }

            if (TryReadOptionValue(token, args, ref i, "--known-failure", out var knownValue, out var knownError))
            {
                if (knownError is not null)
                    return CliParseResult.Fail(knownError);
                if (string.IsNullOrWhiteSpace(knownValue))
                    return CliParseResult.Fail("Option '--known-failure' requires a non-empty test name or pattern.");
                knownFailures.Add(knownValue.Trim());
                continue;
            }

            if (token.Equals("--verify-doc-packages", StringComparison.OrdinalIgnoreCase))
            {
                verifyDocPackages = true;
                continue;
            }

            return CliParseResult.Fail($"Unknown option '{token}' for mode 'full'. Run with --help for usage.");
        }

        if (!explicitFormat && string.Equals(jsonPath, "-", StringComparison.Ordinal))
            outputFormat = ReportOutputFormat.Json;

        return CliParseResult.ForFull(
            new FullCommandOptions(
                RepositoryRoot: string.IsNullOrWhiteSpace(repoRoot) ? null : repoRoot.Trim(),
                VerifyDocPackages: verifyDocPackages,
                KnownFailures: knownFailures,
                Targets: targets,
                MutationOutputDirectory: mutationOutputDir,
                MutationTimeoutSeconds: mutationTimeoutSeconds),
            new ReportOutputOptions(outputFormat, jsonPath, summaryPath));
    }

    private static CliParseResult ParseMutation(ReadOnlySpan<string> args)
    {
        string? baseRef = null;
        var targets = new List<string>();
        string? repoRoot = null;
        var knownFailures = new List<string>();
        string? mutationOutputDir = null;
        int? mutationTimeoutSeconds = null;
        var outputFormat = ReportOutputFormat.Console;
        var explicitFormat = false;
        string? jsonPath = null;
        string? summaryPath = null;

        for (var i = 0; i < args.Length; i++)
        {
            var token = args[i];
            if (TryReadOutputOption(token, args, ref i, ref outputFormat, ref explicitFormat, ref jsonPath, ref summaryPath, out var outputError))
            {
                if (outputError is not null)
                    return CliParseResult.Fail(outputError);
                continue;
            }

            if (TryReadMutationOption(token, args, ref i, ref mutationOutputDir, ref mutationTimeoutSeconds, out var mutationError))
            {
                if (mutationError is not null)
                    return CliParseResult.Fail(mutationError);
                continue;
            }

            if (TryReadOptionValue(token, args, ref i, "--base", out var baseValue, out var baseError))
            {
                if (baseError is not null)
                    return CliParseResult.Fail(baseError);
                if (string.IsNullOrWhiteSpace(baseValue))
                    return CliParseResult.Fail("Option '--base' requires a non-empty Git ref.");
                baseRef = baseValue.Trim();
                continue;
            }

            if (TryReadOptionValue(token, args, ref i, "--target", out var targetValue, out var targetError))
            {
                if (targetError is not null)
                    return CliParseResult.Fail(targetError);
                if (string.IsNullOrWhiteSpace(targetValue))
                    return CliParseResult.Fail("Option '--target' requires a non-empty production path.");
                targets.Add(targetValue.Trim());
                continue;
            }

            if (TryReadOptionValue(token, args, ref i, "--repo", out var repoValue, out var repoError))
            {
                if (repoError is not null)
                    return CliParseResult.Fail(repoError);
                repoRoot = repoValue;
                continue;
            }

            if (TryReadOptionValue(token, args, ref i, "--known-failure", out var knownValue, out var knownError))
            {
                if (knownError is not null)
                    return CliParseResult.Fail(knownError);
                if (string.IsNullOrWhiteSpace(knownValue))
                    return CliParseResult.Fail("Option '--known-failure' requires a non-empty test name or pattern.");
                knownFailures.Add(knownValue.Trim());
                continue;
            }

            return CliParseResult.Fail($"Unknown option '{token}' for mode 'mutation'. Run with --help for usage.");
        }

        if (!explicitFormat && string.Equals(jsonPath, "-", StringComparison.Ordinal))
            outputFormat = ReportOutputFormat.Json;

        return CliParseResult.ForMutation(
            new MutationCommandOptions(
                BaseRef: baseRef,
                Targets: targets,
                RepositoryRoot: string.IsNullOrWhiteSpace(repoRoot) ? null : repoRoot.Trim(),
                KnownFailures: knownFailures,
                MutationOutputDirectory: mutationOutputDir,
                MutationTimeoutSeconds: mutationTimeoutSeconds),
            new ReportOutputOptions(outputFormat, jsonPath, summaryPath));
    }

    private static CliParseResult ParseWeekly(ReadOnlySpan<string> args)
    {
        string? rotationSlot = null;
        var fsCheckSamples = FsCheckHelper.DefaultWeeklySampleCount;
        string? fsCheckSeed = null;
        string? repoRoot = null;
        var knownFailures = new List<string>();
        string? mutationOutputDir = null;
        int? mutationTimeoutSeconds = null;
        var outputFormat = ReportOutputFormat.Console;
        var explicitFormat = false;
        string? jsonPath = null;
        string? summaryPath = null;

        for (var i = 0; i < args.Length; i++)
        {
            var token = args[i];
            if (TryReadOutputOption(token, args, ref i, ref outputFormat, ref explicitFormat, ref jsonPath, ref summaryPath, out var outputError))
            {
                if (outputError is not null)
                    return CliParseResult.Fail(outputError);
                continue;
            }

            if (TryReadMutationOption(token, args, ref i, ref mutationOutputDir, ref mutationTimeoutSeconds, out var mutationError))
            {
                if (mutationError is not null)
                    return CliParseResult.Fail(mutationError);
                continue;
            }

            if (TryReadOptionValue(token, args, ref i, "--rotation-slot", out var slotValue, out var slotError))
            {
                if (slotError is not null)
                    return CliParseResult.Fail(slotError);
                if (string.IsNullOrWhiteSpace(slotValue))
                    return CliParseResult.Fail("Option '--rotation-slot' requires a non-empty slot name or index.");
                rotationSlot = slotValue.Trim();
                continue;
            }

            if (TryReadOptionValue(token, args, ref i, "--fscheck-samples", out var samplesValue, out var samplesError))
            {
                if (samplesError is not null)
                    return CliParseResult.Fail(samplesError);
                if (!int.TryParse(samplesValue?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedSamples) ||
                    parsedSamples < FsCheckHelper.MinSampleCount ||
                    parsedSamples > FsCheckHelper.MaxSampleCount)
                {
                    return CliParseResult.Fail(
                        $"Option '--fscheck-samples' requires an integer between {FsCheckHelper.MinSampleCount} and {FsCheckHelper.MaxSampleCount}.");
                }

                fsCheckSamples = parsedSamples;
                continue;
            }

            if (TryReadOptionValue(token, args, ref i, "--fscheck-seed", out var seedValue, out var seedError))
            {
                if (seedError is not null)
                    return CliParseResult.Fail(seedError);
                if (!FsCheckHelper.TryNormalizeSeed(seedValue, out var normalizedSeed, out var normalizeError))
                    return CliParseResult.Fail($"Option '--fscheck-seed': {normalizeError}");
                fsCheckSeed = normalizedSeed;
                continue;
            }

            if (TryReadOptionValue(token, args, ref i, "--repo", out var repoValue, out var repoError))
            {
                if (repoError is not null)
                    return CliParseResult.Fail(repoError);
                repoRoot = repoValue;
                continue;
            }

            if (TryReadOptionValue(token, args, ref i, "--known-failure", out var knownValue, out var knownError))
            {
                if (knownError is not null)
                    return CliParseResult.Fail(knownError);
                if (string.IsNullOrWhiteSpace(knownValue))
                    return CliParseResult.Fail("Option '--known-failure' requires a non-empty test name or pattern.");
                knownFailures.Add(knownValue.Trim());
                continue;
            }

            return CliParseResult.Fail($"Unknown option '{token}' for mode 'weekly'. Run with --help for usage.");
        }

        if (!explicitFormat && string.Equals(jsonPath, "-", StringComparison.Ordinal))
            outputFormat = ReportOutputFormat.Json;

        return CliParseResult.ForWeekly(
            new WeeklyCommandOptions(
                RotationSlot: rotationSlot,
                FsCheckSamples: fsCheckSamples,
                FsCheckSeed: fsCheckSeed,
                RepositoryRoot: string.IsNullOrWhiteSpace(repoRoot) ? null : repoRoot.Trim(),
                KnownFailures: knownFailures,
                MutationOutputDirectory: mutationOutputDir,
                MutationTimeoutSeconds: mutationTimeoutSeconds),
            new ReportOutputOptions(outputFormat, jsonPath, summaryPath));
    }

    private static CliParseResult ParseFocused(ReadOnlySpan<string> args)
    {
        string? projectPath = null;
        string? filter = null;
        string? repoRoot = null;
        var restore = false;
        var outputFormat = ReportOutputFormat.Console;
        var explicitFormat = false;
        string? jsonPath = null;
        string? summaryPath = null;

        for (var i = 0; i < args.Length; i++)
        {
            var token = args[i];
            if (TryReadOutputOption(token, args, ref i, ref outputFormat, ref explicitFormat, ref jsonPath, ref summaryPath, out var outputError))
            {
                if (outputError is not null)
                    return CliParseResult.Fail(outputError);
                continue;
            }

            if (TryReadOptionValue(token, args, ref i, "--project", out var projectValue, out var projectError))
            {
                if (projectError is not null)
                    return CliParseResult.Fail(projectError);
                projectPath = projectValue;
                continue;
            }

            if (TryReadOptionValue(token, args, ref i, "--filter", out var filterValue, out var filterError))
            {
                if (filterError is not null)
                    return CliParseResult.Fail(filterError);
                filter = filterValue;
                continue;
            }

            if (TryReadOptionValue(token, args, ref i, "--repo", out var repoValue, out var repoError))
            {
                if (repoError is not null)
                    return CliParseResult.Fail(repoError);
                repoRoot = repoValue;
                continue;
            }

            if (token.Equals("--restore", StringComparison.OrdinalIgnoreCase))
            {
                restore = true;
                continue;
            }

            if (token.Equals("--no-restore", StringComparison.OrdinalIgnoreCase))
            {
                restore = false;
                continue;
            }

            return CliParseResult.Fail($"Unknown option '{token}' for mode 'focused'. Run with --help for usage.");
        }

        if (string.IsNullOrWhiteSpace(projectPath))
            return CliParseResult.Fail("Focused verification requires --project <path>.");

        if (string.IsNullOrWhiteSpace(filter))
            return CliParseResult.Fail("Focused verification requires a non-empty --filter <expr>.");

        if (!explicitFormat && string.Equals(jsonPath, "-", StringComparison.Ordinal))
            outputFormat = ReportOutputFormat.Json;

        return CliParseResult.ForFocused(
            new FocusedCommandOptions(
                ProjectPath: projectPath.Trim(),
                Filter: filter.Trim(),
                RepositoryRoot: string.IsNullOrWhiteSpace(repoRoot) ? null : repoRoot.Trim(),
                Restore: restore),
            new ReportOutputOptions(outputFormat, jsonPath, summaryPath));
    }

    private static bool TryReadMutationOption(
        string token,
        ReadOnlySpan<string> args,
        ref int index,
        ref string? mutationOutputDir,
        ref int? mutationTimeoutSeconds,
        out string? error)
    {
        if (TryReadOptionValue(token, args, ref index, "--mutation-output", out var outValue, out var outError))
        {
            if (outError is not null)
            {
                error = outError;
                return true;
            }

            if (string.IsNullOrWhiteSpace(outValue))
            {
                error = "Option '--mutation-output' requires a non-empty directory path.";
                return true;
            }

            mutationOutputDir = outValue.Trim();
            error = null;
            return true;
        }

        if (TryReadOptionValue(token, args, ref index, "--mutation-timeout", out var timeoutValue, out var timeoutError))
        {
            if (timeoutError is not null)
            {
                error = timeoutError;
                return true;
            }

            if (!int.TryParse(timeoutValue?.Trim(), System.Globalization.CultureInfo.InvariantCulture, out var seconds) || seconds <= 0)
            {
                error = "Option '--mutation-timeout' requires a positive integer number of seconds.";
                return true;
            }

            mutationTimeoutSeconds = seconds;
            error = null;
            return true;
        }

        error = null;
        return false;
    }

    private static bool TryReadOutputOption(
        string token,
        ReadOnlySpan<string> args,
        ref int index,
        ref ReportOutputFormat format,
        ref bool explicitFormat,
        ref string? jsonPath,
        ref string? summaryPath,
        out string? error)
    {
        if (TryReadOptionValue(token, args, ref index, "--json", out var jsonValue, out var jsonError))
        {
            if (jsonError is not null)
            {
                error = jsonError;
                return true;
            }

            if (string.IsNullOrWhiteSpace(jsonValue))
            {
                error = "Option '--json' requires a non-empty file path or '-'.";
                return true;
            }

            jsonPath = jsonValue.Trim();
            error = null;
            return true;
        }

        if (TryReadOptionValue(token, args, ref index, "--summary", out var summaryValue, out var summaryError))
        {
            if (summaryError is not null)
            {
                error = summaryError;
                return true;
            }

            if (string.IsNullOrWhiteSpace(summaryValue))
            {
                error = "Option '--summary' requires a non-empty file path.";
                return true;
            }

            summaryPath = summaryValue.Trim();
            error = null;
            return true;
        }

        if (TryReadOptionValue(token, args, ref index, "--format", out var formatValue, out var formatError))
        {
            if (formatError is not null)
            {
                error = formatError;
                return true;
            }

            if (string.Equals(formatValue?.Trim(), "console", StringComparison.OrdinalIgnoreCase))
            {
                format = ReportOutputFormat.Console;
                explicitFormat = true;
                error = null;
                return true;
            }

            if (string.Equals(formatValue?.Trim(), "json", StringComparison.OrdinalIgnoreCase))
            {
                format = ReportOutputFormat.Json;
                explicitFormat = true;
                error = null;
                return true;
            }

            error = $"Unknown value '{formatValue}' for '--format'. Allowed values: console, json.";
            return true;
        }

        error = null;
        return false;
    }

    private static bool TryReadOptionValue(
        string token,
        ReadOnlySpan<string> args,
        ref int index,
        string optionName,
        out string? value,
        out string? error)
    {
        if (token.Equals(optionName, StringComparison.OrdinalIgnoreCase))
        {
            if (index + 1 >= args.Length)
            {
                value = null;
                error = $"Option '{optionName}' requires a value.";
                return true;
            }

            index++;
            value = args[index];
            error = null;
            return true;
        }

        var prefix = optionName + "=";
        if (token.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            value = token[prefix.Length..];
            error = null;
            return true;
        }

        value = null;
        error = null;
        return false;
    }

    private static bool IsHelpFlag(string arg) =>
        arg.Equals("--help", StringComparison.OrdinalIgnoreCase) ||
        arg.Equals("-h", StringComparison.OrdinalIgnoreCase);
}
