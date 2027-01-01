using Aion.Verify.Execution;
using Aion.Verify.Models;

namespace Aion.Verify.Selection;

public interface IGitChangeCollector
{
    Task<GitChangeSet> CollectAsync(
        string repositoryRoot,
        string? explicitBaseRef,
        CancellationToken cancellationToken = default);
}

public sealed class GitChangeCollector(IProcessRunner processRunner) : IGitChangeCollector
{
    private static readonly string[] _defaultBaseCandidates = ["origin/main", "main"];
    private readonly IProcessRunner _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));

    public async Task<GitChangeSet> CollectAsync(
        string repositoryRoot,
        string? explicitBaseRef,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);

        var (baseRef, mergeBase, isVerified, mergeBaseError) = await ResolveMergeBaseAsync(
            repositoryRoot,
            explicitBaseRef,
            cancellationToken);

        var committedTask = isVerified && mergeBase is not null
            ? RunFileListCommandAsync(repositoryRoot, ["-c", "core.quotepath=false", "diff", "--name-only", $"{mergeBase}..HEAD"], cancellationToken)
            : Task.FromResult<IReadOnlyList<string>>([]);

        var stagedTask = RunFileListCommandAsync(repositoryRoot, ["-c", "core.quotepath=false", "diff", "--cached", "--name-only"], cancellationToken);
        var unstagedTask = RunFileListCommandAsync(repositoryRoot, ["-c", "core.quotepath=false", "diff", "--name-only"], cancellationToken);
        var untrackedTask = RunFileListCommandAsync(repositoryRoot, ["-c", "core.quotepath=false", "ls-files", "--others", "--exclude-standard"], cancellationToken);

        await Task.WhenAll(committedTask, stagedTask, unstagedTask, untrackedTask);

        var committed = await committedTask;
        var staged = await stagedTask;
        var unstaged = await unstagedTask;
        var untracked = await untrackedTask;

        var allChanged = committed
            .Concat(staged)
            .Concat(unstaged)
            .Concat(untracked)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return new GitChangeSet(
            BaseRef: baseRef,
            MergeBase: mergeBase,
            IsMergeBaseVerified: isVerified,
            MergeBaseError: mergeBaseError,
            CommittedFiles: committed,
            StagedFiles: staged,
            UnstagedFiles: unstaged,
            UntrackedFiles: untracked,
            AllChangedFiles: allChanged);
    }

    private async Task<(string? BaseRef, string? MergeBase, bool IsVerified, string? Error)> ResolveMergeBaseAsync(
        string repositoryRoot,
        string? explicitBaseRef,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(explicitBaseRef))
        {
            var requested = explicitBaseRef.Trim();
            var verifiedCommit = await TryRunGitAsync(repositoryRoot, ["rev-parse", "--verify", "--quiet", $"{requested}^{{commit}}"], cancellationToken);
            if (verifiedCommit is not { Command.ExitCode: 0 } || string.IsNullOrWhiteSpace(verifiedCommit.StdOut))
            {
                return (requested, null, false,
                    $"Could not verify base ref '{requested}'. Confirm the ref exists locally or fetch it before running standard verification.");
            }

            var mergeBaseResult = await TryRunGitAsync(repositoryRoot, ["merge-base", requested, "HEAD"], cancellationToken);
            if (mergeBaseResult is not { Command.ExitCode: 0 } || string.IsNullOrWhiteSpace(mergeBaseResult.StdOut))
            {
                return (requested, null, false,
                    $"Could not compute git merge-base between '{requested}' and HEAD.");
            }

            return (requested, mergeBaseResult.StdOut.Trim(), true, null);
        }

        foreach (var candidate in _defaultBaseCandidates)
        {
            var verifiedCommit = await TryRunGitAsync(repositoryRoot, ["rev-parse", "--verify", "--quiet", $"{candidate}^{{commit}}"], cancellationToken);
            if (verifiedCommit is not { Command.ExitCode: 0 } || string.IsNullOrWhiteSpace(verifiedCommit.StdOut))
                continue;

            var mergeBaseResult = await TryRunGitAsync(repositoryRoot, ["merge-base", candidate, "HEAD"], cancellationToken);
            if (mergeBaseResult is { Command.ExitCode: 0 } && !string.IsNullOrWhiteSpace(mergeBaseResult.StdOut))
                return (candidate, mergeBaseResult.StdOut.Trim(), true, null);
        }

        return (null, null, false,
            $"Could not verify a merge base automatically (tried {string.Join(", ", _defaultBaseCandidates.Select(c => $"'{c}'"))}). Pass --base <ref> or fetch origin/main.");
    }

    private async Task<IReadOnlyList<string>> RunFileListCommandAsync(
        string repositoryRoot,
        IReadOnlyList<string> args,
        CancellationToken cancellationToken)
    {
        var result = await TryRunGitAsync(repositoryRoot, args, cancellationToken);
        if (result is not { Command.ExitCode: 0 } || string.IsNullOrWhiteSpace(result.StdOut))
            return [];

        return result.StdOut
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(line => NormalizeRepoPath(line))
            .Where(line => line.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(line => line, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private async Task<ProcessExecutionResult?> TryRunGitAsync(
        string repositoryRoot,
        IReadOnlyList<string> args,
        CancellationToken cancellationToken)
    {
        try
        {
            return await _processRunner.RunAsync("git", args, repositoryRoot, cancellationToken);
        }
        catch
        {
            return null;
        }
    }

    public static string NormalizeRepoPath(string rawPath)
    {
        var trimmed = rawPath.Trim().Trim('"');
        var normalized = trimmed.Replace('\\', '/');
        while (normalized.StartsWith("./", StringComparison.Ordinal))
            normalized = normalized[2..];
        return normalized.TrimStart('/');
    }
}
