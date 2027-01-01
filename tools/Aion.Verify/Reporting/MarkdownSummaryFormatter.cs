using System.Globalization;
using System.Text;
using Aion.Verify.Models;

namespace Aion.Verify.Reporting;

/// <summary>
/// Formats a <see cref="VerificationReport"/> as a readable Markdown summary suitable for
/// <c>$GITHUB_STEP_SUMMARY</c> and retained verification artifacts.
/// </summary>
public sealed class MarkdownSummaryFormatter : IVerificationReportFormatter
{
    private const int MaxDisplayedListItems = 25;

    public string Format(VerificationReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var sb = new StringBuilder();
        var title = report.Selection.Mode.ToLowerInvariant() switch
        {
            "mutation" => "# Advisory Mutation Verification",
            "weekly" => "# Advisory Weekly Verification",
            _ => $"# Aion Verification ({report.Selection.Mode})"
        };

        sb.AppendLine(title);
        sb.AppendLine();
        sb.AppendLine($"**Overall outcome:** `{report.OverallOutcome.ToDisplayString()}` · **Mode:** `{report.Selection.Mode}` · **Total elapsed:** `{FormatDuration(report.TotalElapsed)}`");
        sb.AppendLine();
        sb.AppendLine("> Advisory only: enforces no mutation score threshold and does not replace or gate standard CI.");
        sb.AppendLine();

        AppendEnvironmentAndScope(sb, report);
        AppendChecksAndTimings(sb, report);
        AppendPropertyTesting(sb, report);
        AppendDiscoveryParity(sb, report);
        AppendMutationFindings(sb, report);
        AppendLimitations(sb, report);
        AppendUnresolvedOutcomes(sb, report);
        AppendArtifacts(sb, report);

        return sb.ToString();
    }

    private static void AppendEnvironmentAndScope(StringBuilder sb, VerificationReport report)
    {
        sb.AppendLine("## Scope & Environment");
        sb.AppendLine();
        sb.AppendLine("| Field | Value |");
        sb.AppendLine("| --- | --- |");
        sb.AppendLine($"| Started (UTC) | `{report.Environment.StartedAtUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)}` |");
        sb.AppendLine($"| Revision | `{EscapePipe(FormatRevision(report.Environment))}` |");
        if (!string.IsNullOrWhiteSpace(report.Selection.RotationSlot))
            sb.AppendLine($"| Rotation slot | `{EscapePipe(report.Selection.RotationSlot)}` |");
        if (!string.IsNullOrWhiteSpace(report.Selection.RotationWeek))
            sb.AppendLine($"| Rotation week | `{EscapePipe(report.Selection.RotationWeek)}` |");
        if (string.IsNullOrWhiteSpace(report.Selection.RotationSlot))
            sb.AppendLine($"| Merge base | `{EscapePipe(FormatMergeBase(report.Selection))}` |");
        sb.AppendLine($"| .NET SDK | `{EscapePipe(report.Environment.SdkVersion)}` |");
        sb.AppendLine($"| OS | `{EscapePipe(report.Environment.OsDescription)}` |");
        sb.AppendLine($"| Total elapsed | `{FormatDuration(report.TotalElapsed)}` |");
        sb.AppendLine();

        if (!string.IsNullOrWhiteSpace(report.Selection.Reason))
        {
            sb.AppendLine($"**Selection reason:** {report.Selection.Reason}");
            sb.AppendLine();
        }

        if (report.Selection.ExplicitTargets is { Count: > 0 } targets)
        {
            var targetsHeading = string.Equals(report.Selection.Mode, "weekly", StringComparison.OrdinalIgnoreCase)
                ? "**Rotation slot targets:**"
                : "**Explicit `--target` selectors:**";
            sb.AppendLine(targetsHeading);
            foreach (var target in targets.Take(MaxDisplayedListItems))
                sb.AppendLine($"- `{target}`");
            if (targets.Count > MaxDisplayedListItems)
                sb.AppendLine($"- ... (+{targets.Count - MaxDisplayedListItems} more)");
            sb.AppendLine();
        }

        if (report.Selection.ChangedFiles is { Count: > 0 } changedFiles)
        {
            sb.AppendLine($"**Changed files ({changedFiles.Count}):**");
            foreach (var file in changedFiles.Take(MaxDisplayedListItems))
                sb.AppendLine($"- `{file}`");
            if (changedFiles.Count > MaxDisplayedListItems)
                sb.AppendLine($"- ... (+{changedFiles.Count - MaxDisplayedListItems} more)");
            sb.AppendLine();
        }
    }

    private static void AppendChecksAndTimings(StringBuilder sb, VerificationReport report)
    {
        sb.AppendLine("## Checks & Timings");
        sb.AppendLine();
        sb.AppendLine("| Check | Outcome | Elapsed | Summary |");
        sb.AppendLine("| --- | --- | ---: | --- |");
        foreach (var check in report.Checks)
        {
            var summary = string.IsNullOrWhiteSpace(check.Summary) ? check.Description : check.Summary;
            sb.AppendLine($"| `{EscapePipe(check.Name)}` | `{check.Outcome.ToDisplayString()}` | `{FormatDuration(check.Elapsed)}` | {EscapePipe(summary)} |");
        }
        sb.AppendLine();
    }

    private static void AppendPropertyTesting(StringBuilder sb, VerificationReport report)
    {
        var propertyChecks = report.Checks.Where(c => c.PropertyCheck is not null).ToArray();
        if (propertyChecks.Length == 0)
            return;

        sb.AppendLine("## Property Testing (FsCheck)");
        sb.AppendLine();
        sb.AppendLine("| Check | Outcome | Samples | Run Seed | Failing-Step Seed | Elapsed |");
        sb.AppendLine("| --- | --- | ---: | --- | --- | ---: |");

        foreach (var check in propertyChecks)
        {
            var p = check.PropertyCheck!;
            var stepSeed = string.IsNullOrWhiteSpace(p.FailingStepSeed) ? "—" : $"`{EscapePipe(p.FailingStepSeed)}`";
            sb.AppendLine(
                $"| `{EscapePipe(check.Name)}` | `{check.Outcome.ToDisplayString()}` | {p.SampleCount} | `{EscapePipe(p.RunSeed)}` | {stepSeed} | `{FormatDuration(check.Elapsed)}` |");
        }

        sb.AppendLine();

        foreach (var check in propertyChecks)
        {
            var p = check.PropertyCheck!;
            if (!string.IsNullOrWhiteSpace(p.MinimizedCounterexample))
            {
                var falsifiedNote = p.TestsBeforeFailure is int testsBefore
                    ? p.Shrinks is int shrinks
                        ? $" (after {testsBefore} test(s), {shrinks} shrink(s))"
                        : $" (after {testsBefore} test(s))"
                    : string.Empty;
                sb.AppendLine($"**Minimized failure counterexample{falsifiedNote}:**");
                sb.AppendLine("```text");
                sb.AppendLine(p.MinimizedCounterexample);
                sb.AppendLine("```");
                sb.AppendLine();
            }

            if (p.ReplayCommands.Count > 0)
            {
                sb.AppendLine("**Replay instructions:**");
                foreach (var cmd in p.ReplayCommands)
                    sb.AppendLine($"- `{cmd}`");
                sb.AppendLine();
            }
        }
    }

    private static void AppendDiscoveryParity(StringBuilder sb, VerificationReport report)
    {
        var mutatoDiscoveryChecks = report.Checks.Where(c => c.Mutation?.Discovery is not null).ToArray();
        var strykerDiscoveryChecks = report.Checks.Where(c => c.StrykerMutation?.Discovery is not null).ToArray();
        var baselineChecks = report.Checks.Where(c => c.Counts is not null).ToArray();

        if (mutatoDiscoveryChecks.Length == 0 && strykerDiscoveryChecks.Length == 0 && baselineChecks.Length == 0)
            return;

        sb.AppendLine("## Discovery Parity");
        sb.AppendLine();
        sb.AppendLine("| Check | Status | Clean / Baseline | Tool Discovered | Notes |");
        sb.AppendLine("| --- | --- | ---: | ---: | --- |");

        foreach (var check in baselineChecks)
        {
            var counts = check.Counts!;
            sb.AppendLine(
                $"| `{EscapePipe(check.Name)}` | `{check.Outcome.ToDisplayString()}` | {counts.Discovered} | — | passed={counts.Passed}, failed={counts.Failed}, skipped={counts.Skipped} |");
        }

        foreach (var check in mutatoDiscoveryChecks)
        {
            var d = check.Mutation!.Discovery!;
            var status = d.Matched ? "MATCH" : "MISMATCH";
            var notes = d.ExcludedKnownFailureMethods.Count > 0
                ? $"expected={d.ExpectedMutatoDiscovered} after excluding {d.ExcludedKnownFailureMethods.Count} known-failure method(s)"
                : $"expected={d.ExpectedMutatoDiscovered}";
            sb.AppendLine(
                $"| `{EscapePipe(check.Name)}` | `{status}` | {d.CleanDiscovered} | {d.MutatoDiscovered}/{d.ExpectedMutatoDiscovered} | {EscapePipe(notes)} |");
        }

        foreach (var check in strykerDiscoveryChecks)
        {
            var d = check.StrykerMutation!.Discovery!;
            var status = d.IsMatch ? "MATCH" : "MISMATCH";
            var consoleDiscovered = d.ToolConsoleDiscovered.HasValue
                ? d.ToolConsoleDiscovered.Value.ToString(CultureInfo.InvariantCulture)
                : "n/a";
            var notes = d.Mismatches.Count > 0
                ? string.Join("; ", d.Mismatches)
                : $"console={consoleDiscovered}, json={d.ToolJsonDiscovered}, theoryMethods={d.TheoryMethodsReconciled}";
            sb.AppendLine(
                $"| `{EscapePipe(check.Name)}` | `{status}` | {d.BaselineDiscovered} | {d.ToolJsonDiscovered} | {EscapePipe(notes)} |");
        }

        sb.AppendLine();
    }

    private static void AppendMutationFindings(StringBuilder sb, VerificationReport report)
    {
        var mutatoChecks = report.Checks.Where(c => c.Mutation is not null).ToArray();
        var strykerChecks = report.Checks.Where(c => c.StrykerMutation is not null).ToArray();

        if (mutatoChecks.Length == 0 && strykerChecks.Length == 0)
            return;

        sb.AppendLine("## Mutation Findings");
        sb.AppendLine();
        sb.AppendLine("| Tool | Outcome | Killed | Survived | Uncovered | Ignored | Invalid | Crash-only | Timeout | CompileError (in-scope) | Unverified |");
        sb.AppendLine("| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |");

        foreach (var check in mutatoChecks)
        {
            var m = check.Mutation!;
            sb.AppendLine(
                $"| Mutato 0.9.15 | `{check.Outcome.ToDisplayString()}` | {m.Killed} | {m.Survived} | {m.Uncovered} | {m.Ignored} | {m.Invalid} | {m.CrashOnly} | {m.Timeout} | — | {m.Unverified} |");
        }

        foreach (var check in strykerChecks)
        {
            var s = check.StrykerMutation!;
            var c = s.Counts;
            sb.AppendLine(
                $"| {EscapePipe(s.Tool)} {EscapePipe(s.ToolVersion)} | `{check.Outcome.ToDisplayString()}` | {c.Killed} | {c.Survived} | {c.NoCoverage} | {c.Ignored} | — | — | {c.Timeout} | {c.CompileErrorInScope} | — |");
        }

        sb.AppendLine();

        foreach (var check in mutatoChecks)
        {
            var m = check.Mutation!;
            if (m.SelectedSites.Count > 0)
            {
                sb.AppendLine("**Mutato selected sites:**");
                foreach (var site in m.SelectedSites.Take(MaxDisplayedListItems))
                    sb.AppendLine($"- `{site}`");
                sb.AppendLine();
            }

            if (m.MissingOperators.Count > 0)
            {
                sb.AppendLine("**Mutato missing expected operators:**");
                foreach (var missing in m.MissingOperators)
                    sb.AppendLine($"- {missing}");
                sb.AppendLine();
            }

            if (check.Details.Count > 0)
            {
                sb.AppendLine("**Mutato details:**");
                foreach (var detail in check.Details.Take(MaxDisplayedListItems))
                    sb.AppendLine($"- {detail}");
                if (check.Details.Count > MaxDisplayedListItems)
                    sb.AppendLine($"- ... (+{check.Details.Count - MaxDisplayedListItems} more)");
                sb.AppendLine();
            }
        }

        foreach (var check in strykerChecks)
        {
            var s = check.StrykerMutation!;
            if (s.SelectedSites.Count > 0)
            {
                sb.AppendLine("**Stryker.NET selected generic arithmetic sites:**");
                foreach (var site in s.SelectedSites)
                    sb.AppendLine($"- `{site.Symbol}` (`{site.FilePath}:{site.StartLine}-{site.EndLine}`, `{site.MutateArgument}`)");
                sb.AppendLine();
            }

            if (s.ResolvedWrappers.Count > 0)
            {
                sb.AppendLine("**Stryker.NET resolved wrapper mappings:**");
                foreach (var wrapper in s.ResolvedWrappers)
                    sb.AppendLine($"- {wrapper}");
                sb.AppendLine();
            }

            if (s.Survivors.Count > 0)
            {
                sb.AppendLine($"**Stryker.NET survivors ({s.Survivors.Count}):**");
                foreach (var survivor in s.Survivors.Take(MaxDisplayedListItems))
                    sb.AppendLine($"- `{survivor.OperatorName}` ({survivor.Kind}) `{survivor.FilePath}:{survivor.Line}` [{survivor.MutatorName}] -> `{survivor.Replacement}`");
                sb.AppendLine();
            }

            if (s.Uncovered.Count > 0)
            {
                sb.AppendLine($"**Stryker.NET uncovered ({s.Uncovered.Count}):**");
                foreach (var item in s.Uncovered.Take(MaxDisplayedListItems))
                    sb.AppendLine($"- `{item.OperatorName}` ({item.Kind}) `{item.FilePath}:{item.Line}` [{item.MutatorName}] -> `{item.Replacement}`");
                sb.AppendLine();
            }

            if (s.MissedOperators.Count > 0)
            {
                sb.AppendLine("**Stryker.NET missed expected operators:**");
                foreach (var missed in s.MissedOperators)
                    sb.AppendLine($"- `{missed}`");
                sb.AppendLine();
            }
        }
    }

    private static void AppendLimitations(StringBuilder sb, VerificationReport report)
    {
        sb.AppendLine("## Limitations");
        sb.AppendLine();
        sb.AppendLine("- Advisory mode enforces no mutation score threshold and does not block pull request merges.");
        sb.AppendLine("- Mutato 0.9.15 does not mutate generic `INumber<T>` arithmetic operators (`NumericSpanOperations`); Stryker.NET 5.2.0 covers those sites in isolated workspaces.");

        foreach (var check in report.Checks)
        {
            if (check.StrykerMutation is { } stryker && stryker.Counts.ConsoleVsJsonCompileErrorDiscrepancy != 0)
            {
                sb.AppendLine(
                    $"- Stryker.NET project-wide compile-error count discrepancy observed: JSON reported {stryker.Counts.CompileErrorProjectWideJson} vs console {stryker.Counts.CompileErrorProjectWideConsole?.ToString(CultureInfo.InvariantCulture) ?? "n/a"} (discrepancy={stryker.Counts.ConsoleVsJsonCompileErrorDiscrepancy}, in-scope compile errors={stryker.Counts.CompileErrorInScope}).");
            }

            if (check.KnownFailures is { Count: > 0 } knownFailures)
            {
                sb.AppendLine($"- `{check.Name}` recorded {knownFailures.Count} explicitly allowed known failure(s).");
            }
        }

        sb.AppendLine();
    }

    private static void AppendUnresolvedOutcomes(StringBuilder sb, VerificationReport report)
    {
        sb.AppendLine("## Unresolved Outcomes");
        sb.AppendLine();

        var unresolved = report.GetUnresolvedChecks();
        if (unresolved.Count == 0)
        {
            sb.AppendLine("None — all checks passed.");
            sb.AppendLine();
            return;
        }

        var regressions = unresolved.Where(c => c.Outcome == CheckOutcome.Fail).ToArray();
        var advisoryFindings = unresolved.Where(c => c.Outcome == CheckOutcome.Review).ToArray();
        var toolIssues = unresolved.Where(c => c.Outcome is CheckOutcome.Incomplete or CheckOutcome.Blocked).ToArray();
        var notRun = unresolved.Where(c => c.Outcome == CheckOutcome.NotRun).ToArray();

        if (regressions.Length > 0)
        {
            sb.AppendLine("### Behavioral regressions (`FAIL`)");
            sb.AppendLine();
            foreach (var item in regressions)
            {
                var summary = string.IsNullOrWhiteSpace(item.Summary) ? item.Description : item.Summary;
                sb.AppendLine($"- **`[{item.Outcome.ToDisplayString()}]` `{item.Name}`**: {summary}");
            }
            sb.AppendLine();
        }

        if (advisoryFindings.Length > 0)
        {
            sb.AppendLine("### Advisory mutation findings (`REVIEW`)");
            sb.AppendLine();
            foreach (var item in advisoryFindings)
            {
                var summary = string.IsNullOrWhiteSpace(item.Summary) ? item.Description : item.Summary;
                sb.AppendLine($"- **`[{item.Outcome.ToDisplayString()}]` `{item.Name}`**: {summary}");
            }
            sb.AppendLine();
        }

        if (toolIssues.Length > 0)
        {
            sb.AppendLine("### Tool / execution issues (`INCOMPLETE` / `BLOCKED`) — not confirmed regressions");
            sb.AppendLine();
            foreach (var item in toolIssues)
            {
                var summary = string.IsNullOrWhiteSpace(item.Summary) ? item.Description : item.Summary;
                sb.AppendLine($"- **`[{item.Outcome.ToDisplayString()}]` `{item.Name}`**: {summary}");
            }
            sb.AppendLine();
        }

        if (notRun.Length > 0)
        {
            sb.AppendLine("### Out-of-scope / not run (`NOT RUN`)");
            sb.AppendLine();
            foreach (var item in notRun)
            {
                var summary = string.IsNullOrWhiteSpace(item.Summary) ? item.Description : item.Summary;
                sb.AppendLine($"- **`[{item.Outcome.ToDisplayString()}]` `{item.Name}`**: {summary}");
            }
            sb.AppendLine();
        }
    }

    private static void AppendArtifacts(StringBuilder sb, VerificationReport report)
    {
        var artifacts = new List<string>();
        foreach (var check in report.Checks)
        {
            if (check.Mutation is { ArtifactPaths.Count: > 0 } mutato)
                artifacts.AddRange(mutato.ArtifactPaths);

            if (check.StrykerMutation is { Artifacts: var strykerArtifacts })
            {
                AddIfPresent(artifacts, strykerArtifacts.JsonReportPath);
                AddIfPresent(artifacts, strykerArtifacts.HtmlReportPath);
                AddIfPresent(artifacts, strykerArtifacts.ConsoleLogPath);
                AddIfPresent(artifacts, strykerArtifacts.BaselineTrxPath);
            }

            if (check.PropertyCheck is { } propertyCheck)
            {
                AddIfPresent(artifacts, propertyCheck.TrxPath);
                AddIfPresent(artifacts, propertyCheck.LogPath);
            }

            foreach (var detail in check.Details)
            {
                if (detail.StartsWith("TRX:", StringComparison.OrdinalIgnoreCase) ||
                    detail.StartsWith("Log:", StringComparison.OrdinalIgnoreCase) ||
                    detail.StartsWith("Build log:", StringComparison.OrdinalIgnoreCase) ||
                    detail.StartsWith("Test log:", StringComparison.OrdinalIgnoreCase))
                {
                    var colon = detail.IndexOf(':');
                    if (colon >= 0)
                        AddIfPresent(artifacts, detail[(colon + 1)..].Trim());
                }
            }
        }

        var distinct = artifacts.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (distinct.Length == 0)
            return;

        sb.AppendLine("## Artifacts");
        sb.AppendLine();
        foreach (var artifact in distinct)
            sb.AppendLine($"- `{artifact}`");
        sb.AppendLine();
    }

    private static void AddIfPresent(List<string> list, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
            list.Add(value);
    }

    private static string FormatRevision(EnvironmentMetadata env) =>
        string.IsNullOrWhiteSpace(env.Branch)
            ? env.Revision
            : $"{env.Revision} ({env.Branch})";

    private static string FormatMergeBase(VerificationSelection selection)
    {
        if (selection.IsMergeBaseVerified == false)
        {
            var baseLabel = string.IsNullOrWhiteSpace(selection.BaseRef) ? "auto" : selection.BaseRef;
            return $"{baseLabel} (unverified)";
        }

        if (!string.IsNullOrWhiteSpace(selection.BaseRef) && !string.IsNullOrWhiteSpace(selection.MergeBase))
            return $"{selection.BaseRef} -> {selection.MergeBase}";

        if (!string.IsNullOrWhiteSpace(selection.MergeBase))
            return selection.MergeBase;

        return string.IsNullOrWhiteSpace(selection.BaseRef) ? "n/a" : selection.BaseRef;
    }

    private static string FormatDuration(TimeSpan duration) =>
        $"{duration.TotalSeconds.ToString("F3", CultureInfo.InvariantCulture)}s";

    private static string EscapePipe(string value) =>
        value.Replace("|", "\\|", StringComparison.Ordinal)
             .Replace("\r", "", StringComparison.Ordinal)
             .Replace("\n", " ", StringComparison.Ordinal);
}
