using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Aion.Verify.Execution;
using Aion.Verify.Models;

namespace Aion.Verify.Mutation;

public sealed record StrykerParsedReport(
    int Killed,
    int Survived,
    int NoCoverage,
    int IgnoredInScope,
    int Timeout,
    int RuntimeError,
    int CompileErrorInScope,
    int CompileErrorProjectWideJson,
    int? CompileErrorProjectWideConsole,
    int ConsoleVsJsonCompileErrorDiscrepancy,
    int IgnoredProjectWide,
    int? ConsoleDiscoveredTests,
    int JsonDiscoveredTests,
    IReadOnlyDictionary<string, int> JsonTestMethodCounts,
    IReadOnlyList<MutationFindingRecord> Survivors,
    IReadOnlyList<MutationFindingRecord> Uncovered,
    IReadOnlyList<MutationFindingRecord> InScopeCompileErrors,
    IReadOnlyList<string> MissedOperators);

public static partial class StrykerReportParser
{
    public static StrykerParsedReport Parse(
        string jsonText,
        string consoleOutput,
        StrykerArithmeticScope scope)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jsonText);
        ArgumentNullException.ThrowIfNull(consoleOutput);
        ArgumentNullException.ThrowIfNull(scope);

        using var document = JsonDocument.Parse(jsonText);
        var root = document.RootElement;

        var projectRoot = root.TryGetProperty("projectRoot", out var prEl) && prEl.ValueKind == JsonValueKind.String
            ? prEl.GetString()
            : null;

        var killed = 0;
        var survived = 0;
        var noCoverage = 0;
        var ignoredInScope = 0;
        var timeout = 0;
        var runtimeError = 0;
        var compileErrorInScope = 0;
        var compileErrorProjectWideJson = 0;
        var ignoredProjectWide = 0;

        var survivors = new List<MutationFindingRecord>();
        var uncovered = new List<MutationFindingRecord>();
        var inScopeCompileErrors = new List<MutationFindingRecord>();
        var observedSites = new HashSet<(string OperatorName, string Kind)>();

        if (root.TryGetProperty("files", out var filesEl) && filesEl.ValueKind == JsonValueKind.Object)
        {
            foreach (var fileProp in filesEl.EnumerateObject())
            {
                var relativePath = NormalizeCoreRelativePath(fileProp.Name, projectRoot);
                if (!fileProp.Value.TryGetProperty("mutants", out var mutantsEl) ||
                    mutantsEl.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var mutantEl in mutantsEl.EnumerateArray())
                {
                    var status = ReadString(mutantEl, "status") ?? string.Empty;
                    var mutatorName = ReadString(mutantEl, "mutatorName") ?? string.Empty;
                    var replacement = ReadString(mutantEl, "replacement") ?? string.Empty;
                    var line = ReadStartLine(mutantEl);

                    var matchedSite = FindMatchingSite(scope.Sites, relativePath, line);
                    if (matchedSite is null)
                    {
                        if (status.Equals("CompileError", StringComparison.OrdinalIgnoreCase))
                            compileErrorProjectWideJson++;
                        else if (status.Equals("Ignored", StringComparison.OrdinalIgnoreCase))
                            ignoredProjectWide++;
                        continue;
                    }

                    var kind = ClassifyKind(matchedSite, line);
                    var finding = new MutationFindingRecord(
                        FilePath: relativePath,
                        Line: line,
                        OperatorName: matchedSite.OperatorName,
                        Kind: kind,
                        MutatorName: mutatorName,
                        Replacement: replacement,
                        Status: status);

                    if (status.Equals("Ignored", StringComparison.OrdinalIgnoreCase))
                    {
                        ignoredInScope++;
                        continue;
                    }

                    if (status.Equals("CompileError", StringComparison.OrdinalIgnoreCase))
                    {
                        compileErrorInScope++;
                        inScopeCompileErrors.Add(finding);
                        continue;
                    }

                    if (kind is "scalar" or "vector")
                        observedSites.Add((matchedSite.OperatorName, kind));

                    if (status.Equals("Killed", StringComparison.OrdinalIgnoreCase))
                    {
                        killed++;
                    }
                    else if (status.Equals("Survived", StringComparison.OrdinalIgnoreCase))
                    {
                        survived++;
                        survivors.Add(finding);
                    }
                    else if (status.Equals("NoCoverage", StringComparison.OrdinalIgnoreCase))
                    {
                        noCoverage++;
                        uncovered.Add(finding);
                    }
                    else if (status.Equals("Timeout", StringComparison.OrdinalIgnoreCase))
                    {
                        timeout++;
                    }
                    else
                    {
                        runtimeError++;
                    }
                }
            }
        }

        var missedOperators = new List<string>();
        foreach (var site in scope.Sites)
        {
            if (!observedSites.Contains((site.OperatorName, "scalar")))
                missedOperators.Add($"{site.OperatorName} scalar (line {site.ScalarLine})");
            if (!observedSites.Contains((site.OperatorName, "vector")))
                missedOperators.Add($"{site.OperatorName} vector (line {site.VectorLine})");
        }

        var jsonTestMethodCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var jsonDiscoveredTests = 0;
        if (root.TryGetProperty("testFiles", out var testFilesEl) && testFilesEl.ValueKind == JsonValueKind.Object)
        {
            foreach (var testFileProp in testFilesEl.EnumerateObject())
            {
                if (!testFileProp.Value.TryGetProperty("tests", out var testsEl) ||
                    testsEl.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var testEl in testsEl.EnumerateArray())
                {
                    var name = ReadString(testEl, "name");
                    if (string.IsNullOrWhiteSpace(name))
                        continue;

                    var normalizedMethod = TrxReportParser.NormalizeMethodName(name);
                    jsonTestMethodCounts[normalizedMethod] = jsonTestMethodCounts.GetValueOrDefault(normalizedMethod) + 1;
                    jsonDiscoveredTests++;
                }
            }
        }

        var consoleCompileErrors = TryParseInt(ConsoleCompileErrorRegex(), consoleOutput);
        var consoleDiscovered = TryParseInt(ConsoleTestsFoundRegex(), consoleOutput);
        var totalJsonCompileErrors = compileErrorInScope + compileErrorProjectWideJson;
        var discrepancy = consoleCompileErrors.HasValue
            ? Math.Abs(consoleCompileErrors.Value - totalJsonCompileErrors)
            : 0;

        return new StrykerParsedReport(
            Killed: killed,
            Survived: survived,
            NoCoverage: noCoverage,
            IgnoredInScope: ignoredInScope,
            Timeout: timeout,
            RuntimeError: runtimeError,
            CompileErrorInScope: compileErrorInScope,
            CompileErrorProjectWideJson: compileErrorProjectWideJson,
            CompileErrorProjectWideConsole: consoleCompileErrors,
            ConsoleVsJsonCompileErrorDiscrepancy: discrepancy,
            IgnoredProjectWide: ignoredProjectWide,
            ConsoleDiscoveredTests: consoleDiscovered,
            JsonDiscoveredTests: jsonDiscoveredTests,
            JsonTestMethodCounts: jsonTestMethodCounts,
            Survivors: survivors,
            Uncovered: uncovered,
            InScopeCompileErrors: inScopeCompileErrors,
            MissedOperators: missedOperators);
    }

    public static MutationDiscoveryRecord ReconcileDiscovery(
        TrxDiscoverySummary trxBaseline,
        StrykerParsedReport strykerReport)
    {
        ArgumentNullException.ThrowIfNull(trxBaseline);
        ArgumentNullException.ThrowIfNull(strykerReport);

        var mismatches = new List<string>();

        if (trxBaseline.TotalDiscovered <= 0)
            mismatches.Add($"Clean Release TRX baseline discovered {trxBaseline.TotalDiscovered} tests (expected > 0).");

        if (strykerReport.ConsoleDiscoveredTests.HasValue &&
            strykerReport.ConsoleDiscoveredTests.Value != trxBaseline.TotalDiscovered)
        {
            mismatches.Add(
                $"Total test count mismatch: clean Release TRX discovered {trxBaseline.TotalDiscovered}, Stryker console reported {strykerReport.ConsoleDiscoveredTests.Value}.");
        }

        if (strykerReport.JsonDiscoveredTests != trxBaseline.TotalDiscovered)
        {
            mismatches.Add(
                $"JSON test count mismatch: clean Release TRX discovered {trxBaseline.TotalDiscovered}, Stryker JSON testFiles listed {strykerReport.JsonDiscoveredTests}.");
        }

        var allMethods = new SortedSet<string>(trxBaseline.MethodMultiplicities.Keys, StringComparer.Ordinal);
        foreach (var method in strykerReport.JsonTestMethodCounts.Keys)
            allMethods.Add(method);

        var theoryMethodsReconciled = 0;
        foreach (var method in allMethods)
        {
            var expectedCount = trxBaseline.MethodMultiplicities.GetValueOrDefault(method);
            var actualCount = strykerReport.JsonTestMethodCounts.GetValueOrDefault(method);
            if (expectedCount != actualCount)
            {
                mismatches.Add(
                    $"Method multiplicity mismatch for '{method}': baseline TRX has {expectedCount} row(s), Stryker JSON has {actualCount} row(s).");
            }
            else if (expectedCount > 1)
            {
                theoryMethodsReconciled++;
            }
        }

        return new MutationDiscoveryRecord(
            IsMatch: mismatches.Count == 0,
            BaselineDiscovered: trxBaseline.TotalDiscovered,
            ToolConsoleDiscovered: strykerReport.ConsoleDiscoveredTests,
            ToolJsonDiscovered: strykerReport.JsonDiscoveredTests,
            TheoryMethodsReconciled: theoryMethodsReconciled,
            Mismatches: mismatches);
    }

    private static StrykerOperatorSite? FindMatchingSite(
        IReadOnlyList<StrykerOperatorSite> sites,
        string relativePath,
        int line)
    {
        foreach (var site in sites)
        {
            if (site.FilePath.Equals(relativePath, StringComparison.OrdinalIgnoreCase) &&
                line >= site.StartLine &&
                line <= site.EndLine)
            {
                return site;
            }
        }

        return null;
    }

    private static string ClassifyKind(StrykerOperatorSite site, int line)
    {
        if (line == site.ScalarLine)
            return "scalar";
        if (line == site.VectorLine)
            return "vector";
        return "other";
    }

    private static string NormalizeCoreRelativePath(string rawFilePath, string? projectRoot)
    {
        var normalized = rawFilePath.Replace('\\', '/');
        if (!string.IsNullOrWhiteSpace(projectRoot))
        {
            var normalizedRoot = projectRoot.Replace('\\', '/').TrimEnd('/') + "/";
            if (normalized.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
                return normalized[normalizedRoot.Length..];
        }

        const string srcAionMarker = "/src/Aion/";
        var idx = normalized.IndexOf(srcAionMarker, StringComparison.OrdinalIgnoreCase);
        if (idx >= 0)
            return normalized[(idx + srcAionMarker.Length)..];

        if (normalized.StartsWith("src/Aion/", StringComparison.OrdinalIgnoreCase))
            return normalized["src/Aion/".Length..];

        return normalized.TrimStart('/');
    }

    private static string? ReadString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    private static int ReadStartLine(JsonElement mutantElement)
    {
        if (mutantElement.TryGetProperty("location", out var locationEl) &&
            locationEl.ValueKind == JsonValueKind.Object &&
            locationEl.TryGetProperty("start", out var startEl) &&
            startEl.ValueKind == JsonValueKind.Object &&
            startEl.TryGetProperty("line", out var lineEl) &&
            lineEl.TryGetInt32(out var line))
        {
            return line;
        }

        return 0;
    }

    private static int? TryParseInt(Regex regex, string input)
    {
        var match = regex.Match(input);
        if (!match.Success)
            return null;

        return int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }

    [GeneratedRegex(@"(\d+)\s+mutants?\s+got\s+status\s+CompileError", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ConsoleCompileErrorRegex();

    [GeneratedRegex(@"Number\s+of\s+tests\s+found:\s*(\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ConsoleTestsFoundRegex();
}
