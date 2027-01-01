namespace Aion.Verify;

public sealed record FocusedCommandOptions(
    string ProjectPath,
    string Filter,
    string? RepositoryRoot,
    bool Restore);

public sealed record FullCommandOptions(
    string? RepositoryRoot,
    bool VerifyDocPackages,
    IReadOnlyList<string> KnownFailures);

public sealed record CliParseResult(
    bool IsHelp,
    FocusedCommandOptions? Focused,
    FullCommandOptions? Full,
    string? Error)
{
    public static CliParseResult Help() => new(true, null, null, null);
    public static CliParseResult Fail(string error) => new(false, null, null, error);
    public static CliParseResult ForFocused(FocusedCommandOptions options) => new(false, options, null, null);
    public static CliParseResult ForFull(FullCommandOptions options) => new(false, null, options, null);
}

public static class CliOptions
{
    private static readonly HashSet<string> PlannedModes = new(StringComparer.OrdinalIgnoreCase)
    {
        "standard",
        "mutation"
    };

    public static CliParseResult Parse(string[] args)
    {
        if (args.Length == 0)
            return CliParseResult.Fail("Missing mode. Available modes: focused, full. Run with --help for usage.");

        if (args.Any(IsHelpFlag))
            return CliParseResult.Help();

        var mode = args[0];
        if (mode.Equals("focused", StringComparison.OrdinalIgnoreCase))
            return ParseFocused(args.AsSpan(1));

        if (mode.Equals("full", StringComparison.OrdinalIgnoreCase))
            return ParseFull(args.AsSpan(1));

        if (PlannedModes.Contains(mode))
            return CliParseResult.Fail($"Mode '{mode}' is not implemented yet. Available modes: focused, full.");

        return CliParseResult.Fail($"Unknown mode '{mode}'. Available modes: focused, full.");
    }

    public static string UsageText => """
        Aion.Verify - behavior-driven verification runner for Aion

        Usage:
          dotnet run --project tools/Aion.Verify -- focused --project <path> --filter <expr> [options]
          dotnet run --project tools/Aion.Verify -- full [options]

        Available modes:
          focused    Run a fresh incremental Release build and filtered VSTest run for one test project.
          full       Reproduce the complete CI verification locally, independent of the git diff.

        Planned modes (not yet implemented):
          standard   Diff-aware verification for changed files and dependent packages.
          mutation   Scoped mutation testing cross-checks.

        Focused options:
          --project <path>   Required. Path to the target test .csproj (relative to repo root or absolute).
          --filter <expr>    Required. Explicit VSTest filter expression (e.g. FullyQualifiedName~LeanReferenceTest).
          --repo <path>      Optional. Repository root path (defaults to discovering Aion.slnx or .git upward).
          --restore          Optional. Allow NuGet restore during build (default uses --no-restore for offline runs).
          --no-restore       Optional. Explicitly pass --no-restore during build (default).
          -h, --help         Show this help text.

        Full options:
          --repo <path>             Optional. Repository root path (defaults to discovering Aion.slnx or .git upward).
          --verify-doc-packages     Optional. Pass --verify-packages to scripts/docs.py (queries NuGet for tagged versions).
          --known-failure <name>    Optional, repeatable. Distinguish matching pre-existing test failure names without treating them as passes.
          -h, --help                Show this help text.
        """;

    private static CliParseResult ParseFull(ReadOnlySpan<string> args)
    {
        string? repoRoot = null;
        var verifyDocPackages = false;
        var knownFailures = new List<string>();

        for (var i = 0; i < args.Length; i++)
        {
            var token = args[i];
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

        return CliParseResult.ForFull(new FullCommandOptions(
            RepositoryRoot: string.IsNullOrWhiteSpace(repoRoot) ? null : repoRoot.Trim(),
            VerifyDocPackages: verifyDocPackages,
            KnownFailures: knownFailures));
    }

    private static CliParseResult ParseFocused(ReadOnlySpan<string> args)
    {
        string? projectPath = null;
        string? filter = null;
        string? repoRoot = null;
        var restore = false;

        for (var i = 0; i < args.Length; i++)
        {
            var token = args[i];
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

        return CliParseResult.ForFocused(new FocusedCommandOptions(
            ProjectPath: projectPath.Trim(),
            Filter: filter.Trim(),
            RepositoryRoot: string.IsNullOrWhiteSpace(repoRoot) ? null : repoRoot.Trim(),
            Restore: restore));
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
