namespace Aion.Verify.Models;

public sealed record GitChangeSet(
    string? BaseRef,
    string? MergeBase,
    bool IsMergeBaseVerified,
    string? MergeBaseError,
    IReadOnlyList<string> CommittedFiles,
    IReadOnlyList<string> StagedFiles,
    IReadOnlyList<string> UnstagedFiles,
    IReadOnlyList<string> UntrackedFiles,
    IReadOnlyList<string> AllChangedFiles);
