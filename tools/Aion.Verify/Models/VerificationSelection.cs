namespace Aion.Verify.Models;

public sealed record SelectedCheckReason(
    string CheckName,
    string Reason,
    IReadOnlyList<string> TriggeredBy);

public sealed record VerificationSelection(
    string Mode,
    string? ProjectPath,
    string? Filter,
    string? Reason = null,
    string? BaseRef = null,
    string? MergeBase = null,
    bool? IsMergeBaseVerified = null,
    IReadOnlyList<string>? ChangedFiles = null,
    IReadOnlyList<string>? ExplicitTargets = null,
    IReadOnlyList<string>? UnmappedFiles = null,
    IReadOnlyList<SelectedCheckReason>? SelectedChecks = null,
    bool Broadened = false,
    string? RotationSlot = null,
    string? RotationWeek = null);
