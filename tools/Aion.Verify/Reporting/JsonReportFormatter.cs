using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Aion.Verify.Models;

namespace Aion.Verify.Reporting;

public sealed class JsonReportFormatter : IVerificationReportFormatter
{
    public const int SchemaVersion = 1;

    private static readonly JsonSerializerOptions _serializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    public string Format(VerificationReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var totals = report.ComputeTestTotals();
        var unresolved = report.GetUnresolvedChecks();

        var outcomeCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var outcome in Enum.GetValues<CheckOutcome>())
            outcomeCounts[outcome.ToDisplayString()] = report.Checks.Count(c => c.Outcome == outcome);

        var payload = new JsonReportDocument(
            SchemaVersion: SchemaVersion,
            OverallOutcome: report.OverallOutcome.ToDisplayString(),
            ExitCode: report.ExitCode,
            TotalElapsedMs: RoundMs(report.TotalElapsed),
            Environment: new JsonEnvironment(
                Revision: report.Environment.Revision,
                Branch: report.Environment.Branch,
                WorkingChanges: new JsonWorkingTree(
                    IsGitRepository: report.Environment.WorkingChanges.IsGitRepository,
                    IsClean: report.Environment.WorkingChanges.IsClean,
                    ChangedFiles: report.Environment.WorkingChanges.ChangedFiles),
                SdkVersion: report.Environment.SdkVersion,
                OsDescription: report.Environment.OsDescription,
                StartedAtUtc: report.Environment.StartedAtUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)),
            Selection: new JsonSelection(
                Mode: report.Selection.Mode,
                ProjectPath: report.Selection.ProjectPath,
                Filter: report.Selection.Filter,
                Reason: report.Selection.Reason,
                BaseRef: report.Selection.BaseRef,
                MergeBase: report.Selection.MergeBase,
                IsMergeBaseVerified: report.Selection.IsMergeBaseVerified,
                ChangedFiles: report.Selection.ChangedFiles ?? [],
                ExplicitTargets: report.Selection.ExplicitTargets ?? [],
                UnmappedFiles: report.Selection.UnmappedFiles ?? [],
                Broadened: report.Selection.Broadened,
                SelectedChecks: (report.Selection.SelectedChecks ?? [])
                    .Select(s => new JsonSelectedCheck(s.CheckName, s.Reason, s.TriggeredBy))
                    .ToArray(),
                RotationSlot: report.Selection.RotationSlot,
                RotationWeek: report.Selection.RotationWeek),
            Counts: new JsonAggregateCounts(
                Discovered: totals.Discovered,
                Passed: totals.Passed,
                Failed: totals.Failed,
                Skipped: totals.Skipped,
                KnownFailures: totals.KnownFailures,
                SuiteCount: totals.SuiteCount),
            OutcomeCounts: outcomeCounts,
            Checks: report.Checks.Select(c => new JsonCheck(
                Name: c.Name,
                Description: c.Description,
                Outcome: c.Outcome.ToDisplayString(),
                ElapsedMs: RoundMs(c.Elapsed),
                SelectionReason: c.SelectionReason,
                Command: c.Command is null
                    ? null
                    : new JsonCommand(
                        FileName: c.Command.FileName,
                        Arguments: c.Command.Arguments,
                        CommandLine: c.Command.CommandLine,
                        WorkingDirectory: c.Command.WorkingDirectory,
                        ExitCode: c.Command.ExitCode,
                        ElapsedMs: RoundMs(c.Command.Elapsed)),
                Counts: c.Counts is null
                    ? null
                    : new JsonTestCounts(
                        Discovered: c.Counts.Discovered,
                        Passed: c.Counts.Passed,
                        Failed: c.Counts.Failed,
                        Skipped: c.Counts.Skipped),
                Summary: c.Summary,
                Details: c.Details,
                KnownFailures: c.KnownFailures ?? [],
                Mutation: c.Mutation is not null
                    ? new JsonMutationMetrics(
                        Killed: c.Mutation.Killed,
                        Survived: c.Mutation.Survived,
                        Uncovered: c.Mutation.Uncovered,
                        Ignored: c.Mutation.Ignored,
                        Invalid: c.Mutation.Invalid,
                        CrashOnly: c.Mutation.CrashOnly,
                        Timeout: c.Mutation.Timeout,
                        Unverified: c.Mutation.Unverified,
                        SelectedSites: c.Mutation.SelectedSites,
                        MissingOperators: c.Mutation.MissingOperators,
                        ArtifactPaths: c.Mutation.ArtifactPaths,
                        Discovery: c.Mutation.Discovery is null
                            ? null
                            : new JsonMutationDiscovery(
                                CleanDiscovered: c.Mutation.Discovery.CleanDiscovered,
                                ExpectedMutatoDiscovered: c.Mutation.Discovery.ExpectedMutatoDiscovered,
                                MutatoDiscovered: c.Mutation.Discovery.MutatoDiscovered,
                                ExcludedKnownFailureMethods: c.Mutation.Discovery.ExcludedKnownFailureMethods,
                                MissingIdentities: c.Mutation.Discovery.MissingIdentities,
                                ExtraIdentities: c.Mutation.Discovery.ExtraIdentities,
                                Matched: c.Mutation.Discovery.Matched))
                    : c.StrykerMutation,
                PropertyCheck: c.PropertyCheck)).ToArray(),
            UnresolvedChecks: unresolved.Select(u => new JsonUnresolvedCheck(
                Name: u.Name,
                Outcome: u.Outcome.ToDisplayString(),
                Summary: u.Summary ?? u.Description)).ToArray());

        return JsonSerializer.Serialize(payload, _serializerOptions) + Environment.NewLine;
    }

    private static double RoundMs(TimeSpan duration) => Math.Round(duration.TotalMilliseconds, 3);

    private sealed record JsonReportDocument(
        int SchemaVersion,
        string OverallOutcome,
        int ExitCode,
        double TotalElapsedMs,
        JsonEnvironment Environment,
        JsonSelection Selection,
        JsonAggregateCounts Counts,
        IReadOnlyDictionary<string, int> OutcomeCounts,
        IReadOnlyList<JsonCheck> Checks,
        IReadOnlyList<JsonUnresolvedCheck> UnresolvedChecks);

    private sealed record JsonEnvironment(
        string Revision,
        string? Branch,
        JsonWorkingTree WorkingChanges,
        string SdkVersion,
        string OsDescription,
        string StartedAtUtc);

    private sealed record JsonWorkingTree(
        bool IsGitRepository,
        bool IsClean,
        IReadOnlyList<string> ChangedFiles);

    private sealed record JsonSelection(
        string Mode,
        string? ProjectPath,
        string? Filter,
        string? Reason,
        string? BaseRef,
        string? MergeBase,
        bool? IsMergeBaseVerified,
        IReadOnlyList<string> ChangedFiles,
        IReadOnlyList<string> ExplicitTargets,
        IReadOnlyList<string> UnmappedFiles,
        bool Broadened,
        IReadOnlyList<JsonSelectedCheck> SelectedChecks,
        string? RotationSlot,
        string? RotationWeek);

    private sealed record JsonSelectedCheck(
        string CheckName,
        string Reason,
        IReadOnlyList<string> TriggeredBy);

    private sealed record JsonAggregateCounts(
        int Discovered,
        int Passed,
        int Failed,
        int Skipped,
        int KnownFailures,
        int SuiteCount);

    private sealed record JsonCheck(
        string Name,
        string Description,
        string Outcome,
        double ElapsedMs,
        string? SelectionReason,
        JsonCommand? Command,
        JsonTestCounts? Counts,
        string? Summary,
        IReadOnlyList<string> Details,
        IReadOnlyList<string> KnownFailures,
        object? Mutation,
        PropertyCheckData? PropertyCheck);

    private sealed record JsonMutationMetrics(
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
        JsonMutationDiscovery? Discovery);

    private sealed record JsonMutationDiscovery(
        int CleanDiscovered,
        int ExpectedMutatoDiscovered,
        int MutatoDiscovered,
        IReadOnlyList<string> ExcludedKnownFailureMethods,
        IReadOnlyList<string> MissingIdentities,
        IReadOnlyList<string> ExtraIdentities,
        bool Matched);

    private sealed record JsonCommand(
        string FileName,
        IReadOnlyList<string> Arguments,
        string WorkingDirectory,
        string CommandLine,
        int ExitCode,
        double ElapsedMs);

    private sealed record JsonTestCounts(
        int Discovered,
        int Passed,
        int Failed,
        int Skipped);

    private sealed record JsonUnresolvedCheck(
        string Name,
        string Outcome,
        string Summary);
}
