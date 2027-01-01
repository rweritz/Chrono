namespace Aion.Verify.Models;

public sealed record MutationCounts(
    int Killed,
    int Survived,
    int NoCoverage,
    int Ignored,
    int Timeout,
    int CompileErrorInScope,
    int CompileErrorProjectWideJson,
    int? CompileErrorProjectWideConsole,
    int ConsoleVsJsonCompileErrorDiscrepancy);

public sealed record MutationSiteRecord(
    string FilePath,
    string Symbol,
    int StartOffset,
    int EndOffset,
    int StartLine,
    int EndLine,
    string MutateArgument);

public sealed record MutationFindingRecord(
    string FilePath,
    int Line,
    string OperatorName,
    string Kind,
    string MutatorName,
    string Replacement,
    string Status);

public sealed record MutationDiscoveryRecord(
    bool IsMatch,
    int BaselineDiscovered,
    int? ToolConsoleDiscovered,
    int ToolJsonDiscovered,
    int TheoryMethodsReconciled,
    IReadOnlyList<string> Mismatches);

public sealed record MutationArtifactPaths(
    string? OutputDirectory,
    string? ConsoleLogPath,
    string? JsonReportPath,
    string? HtmlReportPath,
    string? BaselineTrxPath);

public sealed record MutationCheckData(
    string Tool,
    string ToolVersion,
    bool Advisory,
    MutationCounts Counts,
    IReadOnlyList<MutationSiteRecord> SelectedSites,
    IReadOnlyList<string> ResolvedWrappers,
    IReadOnlyList<MutationFindingRecord> Survivors,
    IReadOnlyList<MutationFindingRecord> Uncovered,
    IReadOnlyList<string> MissedOperators,
    MutationDiscoveryRecord? Discovery,
    MutationArtifactPaths Artifacts);
