namespace Aion.Verify.Models;

public sealed record SelectedTestProject(
    string ProjectPath,
    string? Filter,
    string Reason);

public sealed record ChangeImpactPlan(
    GitChangeSet Changes,
    IReadOnlyList<string> ExplicitTargets,
    bool HasUnverifiedMergeBase,
    bool IsEmptyDiff,
    bool Broadened,
    IReadOnlyList<string> UnmappedFiles,
    string SummaryReason,
    bool RunConfiguration,
    bool RunLean,
    bool RunRestore,
    bool RunSolutionBuild,
    bool RunPack,
    bool RunPackageConsumers,
    IReadOnlyList<SelectedTestProject> SelectedTestProjects,
    bool RunPostgresExample,
    bool RunDocs,
    bool RunVerifyToolTests,
    bool CoreChanged,
    bool GenericArithmeticChanged,
    bool TestOnlyChanges,
    IReadOnlyList<string> ProductionTargets,
    IReadOnlyList<SelectedCheckReason> Reasons);
