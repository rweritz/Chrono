using System.Text.Json;

namespace Aion.Verify.Mutation;

public sealed record MutatoParsedReport(
    int Killed,
    int Survived,
    int Uncovered,
    int Ignored,
    int Invalid,
    int CrashOnly,
    int Timeout,
    int Unverified,
    IReadOnlyList<string> SelectedSites,
    IReadOnlyList<string> Survivors,
    IReadOnlyList<string> UncoveredFindings,
    IReadOnlyList<string> CrashOnlyFindings,
    IReadOnlyList<string> TestIdentities)
{
    public int Total =>
        Killed + Survived + Uncovered + Ignored + Invalid + CrashOnly + Timeout + Unverified;
}

public static class MutatoReportParser
{
    public static MutatoParsedReport ParseFile(string jsonPath, string? stageRoot = null)
    {
        if (!File.Exists(jsonPath))
            throw new FileNotFoundException($"Mutato JSON report was not written at '{jsonPath}'.", jsonPath);

        return ParseJson(File.ReadAllText(jsonPath), stageRoot);
    }

    public static MutatoParsedReport ParseJson(string json, string? stageRoot = null)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new FormatException($"Invalid Mutato JSON report: {ex.Message}", ex);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("files", out var filesElement) ||
                filesElement.ValueKind != JsonValueKind.Object)
            {
                throw new FormatException("Mutato JSON report is missing the required 'files' object.");
            }

            var killed = 0;
            var survived = 0;
            var uncovered = 0;
            var ignored = 0;
            var invalid = 0;
            var crashOnly = 0;
            var timeout = 0;
            var unverified = 0;

            var selectedSites = new List<string>();
            var survivors = new List<string>();
            var uncoveredFindings = new List<string>();
            var crashOnlyFindings = new List<string>();

            foreach (var fileProp in filesElement.EnumerateObject())
            {
                var normalizedPath = NormalizePath(fileProp.Name, stageRoot);
                if (fileProp.Value.ValueKind != JsonValueKind.Object ||
                    !fileProp.Value.TryGetProperty("mutants", out var mutantsElement) ||
                    mutantsElement.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                var fileMutantCount = 0;
                int? minLine = null;
                int? maxLine = null;

                foreach (var mutant in mutantsElement.EnumerateArray())
                {
                    if (mutant.ValueKind != JsonValueKind.Object)
                        continue;

                    fileMutantCount++;
                    var line = ReadStartLine(mutant);
                    if (line is int lineNumber)
                    {
                        minLine = minLine is null ? lineNumber : Math.Min(minLine.Value, lineNumber);
                        maxLine = maxLine is null ? lineNumber : Math.Max(maxLine.Value, lineNumber);
                    }

                    var status = ReadString(mutant, "status");
                    var statusReason = ReadString(mutant, "statusReason");
                    var mutatorName = ReadString(mutant, "mutatorName");
                    var description = ReadString(mutant, "description");
                    var replacement = ReadString(mutant, "replacement");

                    switch (ClassifyMutant(status, statusReason))
                    {
                        case MutantBucket.Killed:
                            killed++;
                            break;
                        case MutantBucket.Survived:
                            survived++;
                            survivors.Add(FormatFinding(normalizedPath, line, mutatorName, description, replacement));
                            break;
                        case MutantBucket.Uncovered:
                            uncovered++;
                            uncoveredFindings.Add(FormatFinding(normalizedPath, line, mutatorName, description, replacement));
                            break;
                        case MutantBucket.Ignored:
                            ignored++;
                            break;
                        case MutantBucket.Invalid:
                            invalid++;
                            break;
                        case MutantBucket.CrashOnly:
                            crashOnly++;
                            crashOnlyFindings.Add(FormatFinding(normalizedPath, line, mutatorName, description, replacement));
                            break;
                        case MutantBucket.Timeout:
                            timeout++;
                            break;
                        default:
                            unverified++;
                            break;
                    }
                }

                if (fileMutantCount > 0)
                {
                    var range = minLine is not null && maxLine is not null
                        ? minLine == maxLine
                            ? $":{minLine}"
                            : $":{minLine}-{maxLine}"
                        : string.Empty;
                    selectedSites.Add($"{normalizedPath}{range} ({fileMutantCount} {(fileMutantCount == 1 ? "mutant" : "mutants")})");
                }
            }

            var testIdentities = new List<string>();
            if (root.TryGetProperty("testFiles", out var testFilesElement) &&
                testFilesElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var testFileProp in testFilesElement.EnumerateObject())
                {
                    if (testFileProp.Value.ValueKind != JsonValueKind.Object ||
                        !testFileProp.Value.TryGetProperty("tests", out var testsElement) ||
                        testsElement.ValueKind != JsonValueKind.Array)
                    {
                        continue;
                    }

                    foreach (var testEntry in testsElement.EnumerateArray())
                    {
                        var testName = ReadString(testEntry, "name");
                        if (!string.IsNullOrWhiteSpace(testName))
                            testIdentities.Add(testName);
                    }
                }
            }

            return new MutatoParsedReport(
                Killed: killed,
                Survived: survived,
                Uncovered: uncovered,
                Ignored: ignored,
                Invalid: invalid,
                CrashOnly: crashOnly,
                Timeout: timeout,
                Unverified: unverified,
                SelectedSites: selectedSites,
                Survivors: survivors,
                UncoveredFindings: uncoveredFindings,
                CrashOnlyFindings: crashOnlyFindings,
                TestIdentities: testIdentities);
        }
    }

    private enum MutantBucket
    {
        Killed,
        Survived,
        Uncovered,
        Ignored,
        Invalid,
        CrashOnly,
        Timeout,
        Unverified
    }

    private static MutantBucket ClassifyMutant(string? status, string? statusReason)
    {
        if (string.IsNullOrWhiteSpace(status))
            return MutantBucket.Unverified;

        if (status.Equals("Killed", StringComparison.OrdinalIgnoreCase))
        {
            return IsCrashOnlyReason(statusReason)
                ? MutantBucket.CrashOnly
                : MutantBucket.Killed;
        }

        if (status.Equals("Survived", StringComparison.OrdinalIgnoreCase))
            return MutantBucket.Survived;

        if (status.Equals("NoCoverage", StringComparison.OrdinalIgnoreCase) ||
            status.Equals("Uncovered", StringComparison.OrdinalIgnoreCase))
            return MutantBucket.Uncovered;

        if (status.Equals("Ignored", StringComparison.OrdinalIgnoreCase) ||
            status.Equals("Skipped", StringComparison.OrdinalIgnoreCase))
            return MutantBucket.Ignored;

        if (status.Equals("CompileError", StringComparison.OrdinalIgnoreCase) ||
            status.Equals("Invalid", StringComparison.OrdinalIgnoreCase))
            return MutantBucket.Invalid;

        if (status.Equals("RuntimeError", StringComparison.OrdinalIgnoreCase) ||
            status.Equals("Crash", StringComparison.OrdinalIgnoreCase) ||
            status.Equals("CrashOnly", StringComparison.OrdinalIgnoreCase))
            return MutantBucket.CrashOnly;

        if (status.Equals("Timeout", StringComparison.OrdinalIgnoreCase) ||
            status.Equals("TimedOut", StringComparison.OrdinalIgnoreCase))
            return MutantBucket.Timeout;

        return MutantBucket.Unverified;
    }

    private static bool IsCrashOnlyReason(string? statusReason)
    {
        if (string.IsNullOrWhiteSpace(statusReason))
            return false;

        return statusReason.Contains("worker process crashed", StringComparison.OrdinalIgnoreCase) ||
               statusReason.Contains("process crashed", StringComparison.OrdinalIgnoreCase) ||
               statusReason.Contains("crash-only", StringComparison.OrdinalIgnoreCase) ||
               statusReason.Contains("StackOverflowException", StringComparison.OrdinalIgnoreCase) ||
               statusReason.Contains("AccessViolationException", StringComparison.OrdinalIgnoreCase) ||
               statusReason.Contains("OutOfMemoryException", StringComparison.OrdinalIgnoreCase);
    }

    private static int? ReadStartLine(JsonElement mutant)
    {
        if (!mutant.TryGetProperty("location", out var location) || location.ValueKind != JsonValueKind.Object)
            return null;
        if (!location.TryGetProperty("start", out var start) || start.ValueKind != JsonValueKind.Object)
            return null;
        if (!start.TryGetProperty("line", out var lineElement) || !lineElement.TryGetInt32(out var line))
            return null;
        return line;
    }

    private static string? ReadString(JsonElement element, string propertyName) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(propertyName, out var prop) &&
        prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    private static string FormatFinding(
        string normalizedPath,
        int? line,
        string? mutatorName,
        string? description,
        string? replacement)
    {
        var location = line is int l ? $"{normalizedPath}:{l}" : normalizedPath;
        var detail = !string.IsNullOrWhiteSpace(description)
            ? description
            : !string.IsNullOrWhiteSpace(replacement)
                ? replacement
                : "mutation";
        return string.IsNullOrWhiteSpace(mutatorName)
            ? $"{location} {detail}"
            : $"{location} [{mutatorName}] {detail}";
    }

    private static string NormalizePath(string path, string? stageRoot)
    {
        var normalized = path.Replace('\\', '/');
        if (!string.IsNullOrWhiteSpace(stageRoot))
        {
            var normalizedStage = stageRoot.Replace('\\', '/').TrimEnd('/') + "/";
            if (normalized.StartsWith(normalizedStage, StringComparison.OrdinalIgnoreCase))
                return normalized[normalizedStage.Length..];
        }

        var srcIndex = normalized.IndexOf("/src/", StringComparison.OrdinalIgnoreCase);
        if (srcIndex >= 0)
            return normalized[(srcIndex + 1)..];

        return normalized.TrimStart('/');
    }
}
