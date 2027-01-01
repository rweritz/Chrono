namespace Aion.Verify.Models;

public sealed record VerificationSelection(
    string Mode,
    string? ProjectPath,
    string? Filter,
    string? Reason = null);
