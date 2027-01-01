using Aion.Verify.Models;
using Aion.Verify.Mutation;

namespace Aion.Verify.Execution;

public sealed record MutationCheckRequest(
    string RepositoryRoot,
    IReadOnlyList<string> ChangedProductionFiles,
    IReadOnlyList<string> ExplicitTargets,
    bool CoreChanged,
    bool GenericArithmeticChanged,
    bool TestOnlyChanges,
    TrxParseResult? CleanCoreTestBaseline = null,
    IReadOnlyList<string>? KnownFailures = null,
    string? OutputDirectory = null,
    TimeSpan? Timeout = null,
    IReadOnlyDictionary<string, IReadOnlyList<LineRange>>? ChangedLinesByFile = null,
    bool IsFullMode = false,
    bool BuildPassed = true);

/// <summary>
/// Extension seam for scoped mutation testing checks executed during <c>standard</c> and <c>full</c> verification.
/// </summary>
public interface IMutationCheckProvider
{
    Task<IReadOnlyList<CheckResult>> RunAsync(
        MutationCheckRequest request,
        CancellationToken cancellationToken = default);
}
