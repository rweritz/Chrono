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
    bool IsAdvisoryFullMode = false,
    IReadOnlyDictionary<string, IReadOnlyList<LineRange>>? ChangedLinesByFile = null,
    bool IsFullMode = false,
    bool BuildPassed = true);

/// <summary>
/// Extension seam for scoped mutation testing checks executed during <c>standard</c> verification.
/// Follow-up tickets (#176 Mutato 0.9.15, #177 Stryker.NET 5.2.0 fallback) plug into this interface
/// without modifying <c>StandardVerificationRunner</c> or the report schema.
/// </summary>
public interface IMutationCheckProvider
{
    Task<IReadOnlyList<CheckResult>> RunAsync(
        MutationCheckRequest request,
        CancellationToken cancellationToken = default);
}

public sealed class PendingMutationCheckProvider : IMutationCheckProvider
{
    public Task<IReadOnlyList<CheckResult>> RunAsync(
        MutationCheckRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var hasMutationTargets = request.CoreChanged ||
            request.ChangedProductionFiles.Count > 0 ||
            request.ExplicitTargets.Count > 0 ||
            request.TestOnlyChanges;

        if (!hasMutationTargets)
            return Task.FromResult<IReadOnlyList<CheckResult>>([]);

        var checks = new List<CheckResult>();

        var mutatoReason = request.ExplicitTargets.Count > 0
            ? $"Explicit production target(s) specified for scoped mutation verification: {string.Join(", ", request.ExplicitTargets)}."
            : request.TestOnlyChanges
                ? "Test-only change; scoped mutation verification requires --target <production-path> once #176 lands."
                : "Production code changed; scoped Mutato mutation verification applies.";

        checks.Add(new CheckResult(
            Name: "mutation:mutato",
            Description: "Scoped Mutato 0.9.15 mutation check (pending #176)",
            Outcome: CheckOutcome.NotRun,
            Elapsed: TimeSpan.Zero,
            Command: null,
            Counts: null,
            Summary: "Pending Mutato 0.9.15 integration (#176); mutation survivors were not evaluated.",
            Details: ["Tracked in #176; plug in via IMutationCheckProvider."],
            SelectionReason: mutatoReason));

        if (request.GenericArithmeticChanged)
        {
            checks.Add(new CheckResult(
                Name: "mutation:stryker",
                Description: "Scoped Stryker.NET 5.2.0 fallback mutation check (pending #177)",
                Outcome: CheckOutcome.NotRun,
                Elapsed: TimeSpan.Zero,
                Command: null,
                Counts: null,
                Summary: "Pending Stryker.NET 5.2.0 fallback integration (#177); generic-arithmetic/formula mutation survivors were not evaluated.",
                Details: ["Tracked in #177; plug in via IMutationCheckProvider."],
                SelectionReason: "Generic arithmetic, aggregation, or formula code changed where Stryker.NET fallback applies."));
        }

        return Task.FromResult<IReadOnlyList<CheckResult>>(checks);
    }
}
