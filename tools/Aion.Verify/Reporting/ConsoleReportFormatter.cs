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
        if (!string.IsNullOrWhiteSpace(report.Selection.ProjectPath))
            sb.AppendLine($"  Project:       {report.Selection.ProjectPath}");
        if (!string.IsNullOrWhiteSpace(report.Selection.Filter))
            sb.AppendLine($"  Filter:        {report.Selection.Filter}");
        if (!string.IsNullOrWhiteSpace(report.Selection.Reason))
            sb.AppendLine($"  Reason:        {report.Selection.Reason}");

        sb.AppendLine();
        sb.AppendLine("Checks:");
        foreach (var check in report.Checks)
        {
            sb.AppendLine($"  [{check.Outcome.ToDisplayString()}] {check.Name} ({FormatDuration(check.Elapsed)}) - {check.Description}");
            if (check.Command is not null)
                sb.AppendLine($"    Command:     {check.Command.CommandLine} (exit {check.Command.ExitCode})");
            if (check.Counts is not null)
                sb.AppendLine($"    Counts:      discovered={check.Counts.Discovered}, passed={check.Counts.Passed}, failed={check.Counts.Failed}, skipped={check.Counts.Skipped}");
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
        var countedChecks = report.Checks.Where(c => c.Counts is not null).ToArray();
        if (countedChecks.Length > 1)
        {
            var totalDiscovered = countedChecks.Sum(c => c.Counts!.Discovered);
            var totalPassed = countedChecks.Sum(c => c.Counts!.Passed);
            var totalFailed = countedChecks.Sum(c => c.Counts!.Failed);
            var totalSkipped = countedChecks.Sum(c => c.Counts!.Skipped);
            sb.AppendLine($"Test totals:     discovered={totalDiscovered}, passed={totalPassed}, failed={totalFailed}, skipped={totalSkipped} ({countedChecks.Length} suites)");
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
}
