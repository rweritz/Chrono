namespace Aion.Verify.Models;

public sealed record MutationDiscoveryComparison(
    int CleanDiscovered,
    int ExpectedMutatoDiscovered,
    int MutatoDiscovered,
    IReadOnlyList<string> ExcludedKnownFailureMethods,
    IReadOnlyList<string> MissingIdentities,
    IReadOnlyList<string> ExtraIdentities,
    bool Matched);

public sealed record MutationMetrics(
    int Killed,
    int Survived,
    int Uncovered,
    int Ignored,
    int Invalid,
    int CrashOnly,
    int Timeout,
    int Unverified,
    IReadOnlyList<string> SelectedSites,
    IReadOnlyList<string> MissingOperators,
    IReadOnlyList<string> ArtifactPaths,
    MutationDiscoveryComparison? Discovery = null)
{
    public int Total =>
        Killed + Survived + Uncovered + Ignored + Invalid + CrashOnly + Timeout + Unverified;
}
