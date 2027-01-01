namespace Aion.Verify.Models;

public sealed record WorkingTreeStatus(
    bool IsGitRepository,
    bool IsClean,
    IReadOnlyList<string> ChangedFiles);

public sealed record EnvironmentMetadata(
    string Revision,
    string? Branch,
    WorkingTreeStatus WorkingChanges,
    string SdkVersion,
    string OsDescription,
    DateTimeOffset StartedAtUtc);
