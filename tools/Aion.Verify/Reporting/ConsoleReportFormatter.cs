using System.Globalization;
using System.Text;
using Aion.Verify.Models;

namespace Aion.Verify.Reporting;

public sealed class ConsoleReportFormatter : IVerificationReportFormatter
{
    private const int MaxDisplayedChanges = 20;

    public string Format(VerificationReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var sb = new StringBuilder();
        sb.AppendLine("=== Aion.Verify ===");
        sb.AppendLine($"Mode:            {report.Selection.Mode}");
        sb.AppendLine($"Started (UTC):   {report.Environment.StartedAtUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)}");
        sb.AppendLine($"Revision:        {FormatRevision(report.Environment)}");
        sb.AppendLine($"Working tree:    {FormatWorkingTree(report.Environment.WorkingChanges)}");
        if (report.Environment.WorkingChanges.IsGitRepository && !report.Environment.WorkingChanges.IsClean)
        {
            var changes = report.Environment.WorkingChanges.ChangedFiles;
            foreach (var entry in changes.Take(MaxDisplayedChanges))
                sb.AppendLine($"                 {entry}");

            if (changes.Count > MaxDisplayedChanges)
                sb.AppendLine($"                 ... (+{changes.Count - MaxDisplayedChanges} more)");
        }

        sb.AppendLine($".NET SDK:        {report.Environment.SdkVersion}");
        sb.AppendLine($"OS:              {report.Environment.OsDescription}");

        sb.AppendLine();
        sb.AppendLine("Selection:");
        if (!string.IsNullOrWhiteSpace(report.Selection.RotationSlot))
            sb.AppendLine($"  Rotation slot:   {report.Selection.RotationSlot}");
        if (!string.IsNullOrWhiteSpace(report.Selection.RotationWeek))
            sb.AppendLine($"  Rotation week:   {report.Selection.RotationWeek}");
        if (!string.IsNullOrWhiteSpace(report.Selection.ProjectPath))
            sb.AppendLine($"  Project:       {report.Selection.ProjectPath}");
        if (!string.IsNullOrWhiteSpace(report.Selection.Filter))
            sb.AppendLine($"  Filter:        {report.Selection.Filter}");
        if (!string.IsNullOrWhiteSpace(report.Selection.BaseRef) || !string.IsNullOrWhiteSpace(report.Selection.MergeBase) || report.Selection.IsMergeBaseVerified.HasValue)
        {
            var baseLabel = string.IsNullOrWhiteSpace(report.Selection.BaseRef) ? "auto" : report.Selection.BaseRef;
            var mergeBaseText = report.Selection.IsMergeBaseVerified == false
                ? $"{baseLabel} (unverified)"
                : string.IsNullOrWhiteSpace(report.Selection.MergeBase)
                    ? baseLabel
                    : $"{baseLabel} -> {report.Selection.MergeBase}";
            sb.AppendLine($"  Merge base:    {mergeBaseText}");
        }
        if (report.Selection.ChangedFiles is { Count: > 0 } changedFiles)
        {
            sb.AppendLine($"  Changed files: {changedFiles.Count}");
            foreach (var file in changedFiles.Take(MaxDisplayedChanges))
                sb.AppendLine($"                 {file}");
            if (changedFiles.Count > MaxDisplayedChanges)
                sb.AppendLine($"                 ... (+{changedFiles.Count - MaxDisplayedChanges} more)");
        }
        if (report.Selection.ExplicitTargets is { Count: > 0 } explicitTargets)
        {
            sb.AppendLine($"  Targets:       {string.Join(", ", explicitTargets)}");
        }
        if (report.Selection.UnmappedFiles is { Count: > 0 } unmappedFiles)
        {
            sb.AppendLine($"  Unmapped:      {string.Join(", ", unmappedFiles)}");
        }
        if (report.Selection.Broadened)
            sb.AppendLine("  Broadened:     yes");
        if (!string.IsNullOrWhiteSpace(report.Selection.Reason))
            sb.AppendLine($"  Reason:        {report.Selection.Reason}");
        if (report.Selection.SelectedChecks is { Count: > 0 } selectedChecks)
        {
            sb.AppendLine("  Selected checks:");
            foreach (var selected in selectedChecks)
            {
                var triggers = selected.TriggeredBy.Count > 0 ? $" [triggered by: {string.Join(", ", selected.TriggeredBy)}]" : "";
                sb.AppendLine($"    - {selected.CheckName}: {selected.Reason}{triggers}");
            }
        }

        sb.AppendLine();
        sb.AppendLine("Checks:");
        foreach (var check in report.Checks)
        {
            sb.AppendLine($"  [{check.Outcome.ToDisplayString()}] {check.Name} ({FormatDuration(check.Elapsed)}) - {check.Description}");
            if (!string.IsNullOrWhiteSpace(check.SelectionReason))
                sb.AppendLine($"    Selected:    {check.SelectionReason}");
            if (check.Command is not null)
                sb.AppendLine($"    Command:     {check.Command.CommandLine} (exit {check.Command.ExitCode})");
            if (check.Counts is not null)
                sb.AppendLine($"    Counts:      discovered={check.Counts.Discovered}, passed={check.Counts.Passed}, failed={check.Counts.Failed}, skipped={check.Counts.Skipped}");
            if (check.Mutation is { } mutation)
            {
                var unverifiedSuffix = mutation.Unverified > 0 ? $", unverified={mutation.Unverified}" : "";
                sb.AppendLine($"    Mutation:    killed={mutation.Killed}, survived={mutation.Survived}, uncovered={mutation.Uncovered}, ignored={mutation.Ignored}, invalid={mutation.Invalid}, crashOnly={mutation.CrashOnly}, timeout={mutation.Timeout}{unverifiedSuffix}");
                if (mutation.Discovery is { } discovery)
                {
                    var status = discovery.Matched ? "matched" : "MISMATCH";
                    var excludedNote = discovery.ExcludedKnownFailureMethods.Count > 0
                        ? $"; clean TRX={discovery.CleanDiscovered}, excluded known-failure methods={discovery.ExcludedKnownFailureMethods.Count}"
                        : "";
                    sb.AppendLine($"    Discovery:   {status} ({discovery.MutatoDiscovered}/{discovery.ExpectedMutatoDiscovered} cases{excludedNote})");
                }
                if (mutation.SelectedSites.Count > 0)
                {
                    foreach (var site in mutation.SelectedSites)
                        sb.AppendLine($"    Site:        {site}");
                }
                if (mutation.MissingOperators.Count > 0)
                {
                    foreach (var missingOp in mutation.MissingOperators)
                        sb.AppendLine($"    Missing op:  {missingOp}");
                }
                if (mutation.ArtifactPaths.Count > 0)
                {
                    foreach (var artifact in mutation.ArtifactPaths)
                        sb.AppendLine($"    Artifact:    {artifact}");
                }
            }
            if (check.StrykerMutation is { } strykerMutation)
                AppendMutationDetails(sb, strykerMutation);
            if (check.PropertyCheck is { } propertyCheck)
                AppendPropertyDetails(sb, propertyCheck);
            if (!string.IsNullOrWhiteSpace(check.Summary))
                sb.AppendLine($"    Summary:     {check.Summary}");
            foreach (var detail in check.Details)
                sb.AppendLine($"    Detail:      {detail}");
            if (check.KnownFailures is { Count: > 0 })
            {
                foreach (var known in check.KnownFailures)
                    sb.AppendLine($"    Known fail:  {known}");
            }
        }

        sb.AppendLine();
        var totals = report.ComputeTestTotals();
        if (totals.SuiteCount > 1)
            sb.AppendLine($"Test totals:     discovered={totals.Discovered}, passed={totals.Passed}, failed={totals.Failed}, skipped={totals.Skipped} ({totals.SuiteCount} suites)");
        if (totals.KnownFailures > 0)
            sb.AppendLine($"Known failures:  {totals.KnownFailures}");

        var unresolved = report.GetUnresolvedChecks();
        if (unresolved.Count > 0)
        {
            sb.AppendLine("Unresolved:");
            foreach (var item in unresolved)
            {
                var summary = string.IsNullOrWhiteSpace(item.Summary) ? item.Description : item.Summary;
                sb.AppendLine($"  [{item.Outcome.ToDisplayString()}] {item.Name}: {summary}");
            }
        }

        var outcomeSummary = string.Join(", ",
            Enum.GetValues<CheckOutcome>()
                .Select(outcome => $"{outcome.ToDisplayString()}={report.Checks.Count(c => c.Outcome == outcome)}"));
        sb.AppendLine($"Outcomes:        {outcomeSummary}");
        sb.AppendLine($"Total elapsed:   {FormatDuration(report.TotalElapsed)}");
        sb.AppendLine($"Overall: {report.OverallOutcome.ToDisplayString()} (exit {report.ExitCode})");

        return sb.ToString();
    }

    private static string FormatRevision(EnvironmentMetadata env) =>
        string.IsNullOrWhiteSpace(env.Branch)
            ? env.Revision
            : $"{env.Revision} ({env.Branch})";

    private static string FormatWorkingTree(WorkingTreeStatus status)
    {
        if (!status.IsGitRepository)
            return "not a git repository";

        if (status.IsClean)
            return "clean";

        var suffix = status.ChangedFiles.Count == 1 ? "change" : "changes";
        return $"dirty ({status.ChangedFiles.Count} {suffix})";
    }

    private static string FormatDuration(TimeSpan duration) =>
        $"{duration.TotalSeconds.ToString("F3", CultureInfo.InvariantCulture)}s";

    private static void AppendMutationDetails(StringBuilder sb, MutationCheckData mutation)
    {
        var counts = mutation.Counts;
        var consoleCompileText = counts.CompileErrorProjectWideConsole.HasValue
            ? counts.CompileErrorProjectWideConsole.Value.ToString(CultureInfo.InvariantCulture)
            : "n/a";
        sb.AppendLine(
            $"    Mutation:    tool={mutation.Tool} {mutation.ToolVersion}, advisory={(mutation.Advisory ? "yes" : "no")}, " +
            $"killed={counts.Killed}, survived={counts.Survived}, noCoverage={counts.NoCoverage}, ignored={counts.Ignored}, timeout={counts.Timeout}, " +
            $"compileErrorInScope={counts.CompileErrorInScope}, compileErrorProjectWide={counts.CompileErrorProjectWideJson} " +
            $"(console={consoleCompileText}, discrepancy={counts.ConsoleVsJsonCompileErrorDiscrepancy})");

        if (mutation.Discovery is { } discovery)
        {
            var consoleDiscovered = discovery.ToolConsoleDiscovered.HasValue
                ? discovery.ToolConsoleDiscovered.Value.ToString(CultureInfo.InvariantCulture)
                : "n/a";
            sb.AppendLine(
                $"    Discovery:   match={(discovery.IsMatch ? "yes" : "no")}, baseline={discovery.BaselineDiscovered}, " +
                $"console={consoleDiscovered}, json={discovery.ToolJsonDiscovered}, theoryMethods={discovery.TheoryMethodsReconciled}");
            foreach (var mismatch in discovery.Mismatches)
                sb.AppendLine($"    Mismatch:    {mismatch}");
        }

        if (mutation.SelectedSites.Count > 0)
        {
            var siteText = string.Join(", ",
                mutation.SelectedSites.Select(s => $"{s.Symbol} ({s.MutateArgument}, lines {s.StartLine}-{s.EndLine})"));
            sb.AppendLine($"    Sites:       {siteText}");
        }

        if (mutation.ResolvedWrappers.Count > 0)
        {
            foreach (var wrapper in mutation.ResolvedWrappers)
                sb.AppendLine($"    Wrapper:     {wrapper}");
        }

        if (mutation.Survivors.Count > 0)
        {
            sb.AppendLine($"    Survivors:   {mutation.Survivors.Count}");
            foreach (var survivor in mutation.Survivors)
                sb.AppendLine($"                 {survivor.OperatorName} ({survivor.Kind}) {survivor.FilePath}:{survivor.Line} [{survivor.MutatorName}] -> {survivor.Replacement}");
        }

        if (mutation.Uncovered.Count > 0)
        {
            sb.AppendLine($"    Uncovered:   {mutation.Uncovered.Count}");
            foreach (var item in mutation.Uncovered)
                sb.AppendLine($"                 {item.OperatorName} ({item.Kind}) {item.FilePath}:{item.Line} [{item.MutatorName}] -> {item.Replacement}");
        }

        if (mutation.MissedOperators.Count > 0)
        {
            sb.AppendLine($"    Missed ops:  {string.Join(", ", mutation.MissedOperators)}");
        }

        var artifactParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(mutation.Artifacts.JsonReportPath))
            artifactParts.Add($"json={mutation.Artifacts.JsonReportPath}");
        if (!string.IsNullOrWhiteSpace(mutation.Artifacts.HtmlReportPath))
            artifactParts.Add($"html={mutation.Artifacts.HtmlReportPath}");
        if (!string.IsNullOrWhiteSpace(mutation.Artifacts.ConsoleLogPath))
            artifactParts.Add($"log={mutation.Artifacts.ConsoleLogPath}");
        if (!string.IsNullOrWhiteSpace(mutation.Artifacts.BaselineTrxPath))
            artifactParts.Add($"trx={mutation.Artifacts.BaselineTrxPath}");
        if (artifactParts.Count > 0)
            sb.AppendLine($"    Artifacts:   {string.Join("; ", artifactParts)}");
    }

    private static void AppendPropertyDetails(StringBuilder sb, PropertyCheckData property)
    {
        sb.AppendLine(
            $"    Property:    {property.Framework} (samples={property.SampleCount}, seed={property.RunSeed})");
        if (!string.IsNullOrWhiteSpace(property.FailingStepSeed))
            sb.AppendLine($"    Step seed:   {property.FailingStepSeed}");
        if (property.TestsBeforeFailure is int testsBefore)
        {
            var shrinkText = property.Shrinks is int shrinks ? $", shrinks={shrinks}" : "";
            sb.AppendLine($"    Falsified:   after {testsBefore} test(s){shrinkText}");
        }
        if (!string.IsNullOrWhiteSpace(property.MinimizedCounterexample))
            sb.AppendLine($"    Counterex.:  {property.MinimizedCounterexample}");
        foreach (var replay in property.ReplayCommands)
            sb.AppendLine($"    Replay:      {replay}");
        var artifactParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(property.TrxPath))
            artifactParts.Add($"trx={property.TrxPath}");
        if (!string.IsNullOrWhiteSpace(property.LogPath))
            artifactParts.Add($"log={property.LogPath}");
        if (artifactParts.Count > 0)
            sb.AppendLine($"    Artifacts:   {string.Join("; ", artifactParts)}");
    }
}
