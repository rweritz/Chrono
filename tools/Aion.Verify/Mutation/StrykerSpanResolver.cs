using System.Text.RegularExpressions;
using Aion.Verify.Selection;

namespace Aion.Verify.Mutation;

public sealed record StrykerOperatorSite(
    string FilePath,
    string OperatorName,
    int StartOffset,
    int EndOffset,
    int StartLine,
    int EndLine,
    int ScalarLine,
    int VectorLine)
{
    public string MutateArgument => $"{FilePath}{{{StartOffset}..{EndOffset}}}";
}

public sealed record StrykerArithmeticScope(
    IReadOnlyList<StrykerOperatorSite> Sites,
    IReadOnlyList<string> TriggerPaths,
    IReadOnlyList<string> ResolvedWrappers,
    IReadOnlyList<string> ResolutionErrors)
{
    public bool IsEmpty => Sites.Count == 0;
}

public static partial class StrykerSpanResolver
{
    public const string NumericSpanOperationsCoreRelativePath = "Internal/Operations/NumericSpanOperations.cs";
    public const string NumericSpanOperationsRepoRelativePath = "src/Aion/Internal/Operations/NumericSpanOperations.cs";

    private static readonly string[] _canonicalOperatorNames =
    [
        "AddOperator<T>",
        "SubtractOperator<T>",
        "MultiplyOperator<T>",
        "DivideOperator<T>"
    ];

    private static readonly HashSet<string> _directArithmeticFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "NumericSpanOperations.cs",
        "SortedArrayMath.cs",
        "AdaptiveWindow.Operations.cs",
        "AdaptiveBlock.cs",
        "SlotWindow.cs"
    };

    private static readonly Dictionary<string, string> _wrapperDescriptions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["src/Aion/TimeSeriesMath.cs"] = "TimeSeriesMath delegating wrappers",
        ["src/Aion/TimeSeries.cs"] = "TimeSeries arithmetic operators and Combine/Transform dispatch",
        ["src/Aion/TimeSeries.Metadata.cs"] = "Named TimeSeries arithmetic operator wrappers",
        ["src/Aion.NodaTime/NodaTimeSeriesMath.cs"] = "NodaTimeSeriesMath delegating wrappers",
        ["src/Aion.NodaTime/NodaTimeSeries.cs"] = "NodaTimeSeries arithmetic operator wrappers",
        ["src/Aion.NodaTime/NodaTimeSeries.Metadata.cs"] = "Named NodaTimeSeries arithmetic operator wrappers"
    };

    public static IReadOnlyList<string> ExpandCandidatesWithChangedLines(
        IReadOnlyList<string> productionTargets,
        IReadOnlyDictionary<string, IReadOnlyList<LineRange>>? changedLinesByFile)
    {
        if (changedLinesByFile is null || changedLinesByFile.Count == 0)
            return productionTargets;

        var expanded = new List<string>();
        foreach (var path in productionTargets)
        {
            var normalized = GitChangeCollector.NormalizeRepoPath(path);
            if (changedLinesByFile.TryGetValue(normalized, out var ranges) && ranges.Count > 0)
            {
                foreach (var range in ranges)
                    expanded.Add($"{normalized}:{range.Start}-{range.End}");
            }
            else
            {
                expanded.Add(normalized);
            }
        }

        return expanded;
    }

    public static StrykerArithmeticScope Resolve(
        string repositoryRoot,
        IReadOnlyList<string> candidatePaths,
        bool includeAllOperators = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);
        ArgumentNullException.ThrowIfNull(candidatePaths);

        var triggers = new List<string>();
        var resolvedWrappers = new List<string>();
        var requestedOperators = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var numericOpsLineRanges = new List<LineRange>();
        var includeAllFromTrigger = includeAllOperators;

        foreach (var rawPath in candidatePaths)
        {
            if (string.IsNullOrWhiteSpace(rawPath))
                continue;

            var (normalizedPath, operatorFilter, lineRange) = SplitPathAndFilter(rawPath);
            if (normalizedPath.Length == 0)
                continue;

            if (_wrapperDescriptions.TryGetValue(normalizedPath, out var wrapperDesc))
            {
                AddUnique(triggers, normalizedPath);
                if (operatorFilter is not null)
                    requestedOperators.Add(operatorFilter);
                else
                    includeAllFromTrigger = true;

                AddUnique(
                    resolvedWrappers,
                    $"{normalizedPath} ({wrapperDesc}) -> {NumericSpanOperationsCoreRelativePath}");
                continue;
            }

            if (IsDirectArithmeticPath(normalizedPath))
            {
                if (lineRange is LineRange slotRange &&
                    normalizedPath.Equals("src/Aion/Internal/Storage/SlotWindow.cs", StringComparison.OrdinalIgnoreCase) &&
                    !OverlapsSlotWindowArithmeticRange(repositoryRoot, slotRange))
                {
                    continue;
                }

                AddUnique(triggers, normalizedPath);
                if (operatorFilter is not null)
                {
                    requestedOperators.Add(operatorFilter);
                }
                else if (lineRange is LineRange opsRange &&
                         normalizedPath.Equals(NumericSpanOperationsRepoRelativePath, StringComparison.OrdinalIgnoreCase))
                {
                    numericOpsLineRanges.Add(opsRange);
                }
                else
                {
                    includeAllFromTrigger = true;
                }
            }
        }

        if (!includeAllFromTrigger && requestedOperators.Count == 0 && numericOpsLineRanges.Count == 0)
        {
            return new StrykerArithmeticScope([], [], [], []);
        }

        var operatorNames = includeAllFromTrigger || numericOpsLineRanges.Count > 0
            ? _canonicalOperatorNames
            : _canonicalOperatorNames.Where(op => MatchesRequestedOperator(op, requestedOperators)).ToArray();

        if (operatorNames.Length == 0)
        {
            return new StrykerArithmeticScope(
                [],
                triggers,
                resolvedWrappers,
                [$"No canonical generic arithmetic operator matched filter(s): {string.Join(", ", requestedOperators)}."]);
        }

        var opsFullPath = Path.Combine(
            Path.GetFullPath(repositoryRoot),
            "src",
            "Aion",
            "Internal",
            "Operations",
            "NumericSpanOperations.cs");

        if (!File.Exists(opsFullPath))
        {
            return new StrykerArithmeticScope(
                [],
                triggers,
                resolvedWrappers,
                [$"Missing generic arithmetic operator file '{NumericSpanOperationsRepoRelativePath}'."]);
        }

        var sourceText = File.ReadAllText(opsFullPath);
        var sites = new List<StrykerOperatorSite>();
        var errors = new List<string>();

        foreach (var operatorName in operatorNames)
        {
            if (TryResolveOperatorSpan(sourceText, operatorName, out var site, out var error))
            {
                if (!includeAllFromTrigger && numericOpsLineRanges.Count > 0)
                {
                    var matchedExplicit = requestedOperators.Count > 0 && MatchesRequestedOperator(operatorName, requestedOperators);
                    var overlapsRange = numericOpsLineRanges.Any(r => site!.StartLine <= r.End && site.EndLine >= r.Start);
                    if (!matchedExplicit && !overlapsRange)
                        continue;
                }

                sites.Add(site!);
            }
            else
            {
                errors.Add(error!);
            }
        }

        return new StrykerArithmeticScope(sites, triggers, resolvedWrappers, errors);
    }

    public static bool IsArithmeticCandidatePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;

        var (normalized, _, _) = SplitPathAndFilter(path);
        return _wrapperDescriptions.ContainsKey(normalized) || IsDirectArithmeticPath(normalized);
    }

    private static bool IsDirectArithmeticPath(string normalizedPath)
    {
        if (normalizedPath.Equals("src/Aion", StringComparison.OrdinalIgnoreCase) ||
            normalizedPath.Equals("src/Aion/Internal/Operations", StringComparison.OrdinalIgnoreCase) ||
            normalizedPath.StartsWith("src/Aion/Internal/Operations/", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!normalizedPath.StartsWith("src/Aion/", StringComparison.OrdinalIgnoreCase))
            return false;

        var fileName = Path.GetFileName(normalizedPath);
        return _directArithmeticFileNames.Contains(fileName);
    }

    private static (string Path, string? OperatorFilter, LineRange? Range) SplitPathAndFilter(string rawPath)
    {
        var trimmed = rawPath.Trim();
        string pathPart = trimmed;
        string? operatorPart = null;
        LineRange? lineRange = null;

        // Avoid splitting a Windows drive prefix (e.g., C:\...) by searching after index 2.
        var searchStart = trimmed.Length >= 2 && trimmed[1] == ':' ? 2 : 0;
        var colonIndex = trimmed.IndexOf(':', searchStart);
        if (colonIndex > searchStart)
        {
            pathPart = trimmed[..colonIndex];
            var suffix = trimmed[(colonIndex + 1)..].Trim();
            if (suffix.Length > 0)
            {
                var lineMatch = NumericLineRangeRegex().Match(suffix);
                if (lineMatch.Success)
                {
                    var start = int.Parse(lineMatch.Groups["start"].Value, System.Globalization.CultureInfo.InvariantCulture);
                    var end = lineMatch.Groups["end"].Success
                        ? int.Parse(lineMatch.Groups["end"].Value, System.Globalization.CultureInfo.InvariantCulture)
                        : start;
                    if (end < start)
                        (start, end) = (end, start);
                    lineRange = new LineRange(start, end);
                }
                else
                {
                    operatorPart = suffix;
                }
            }
        }

        var normalized = GitChangeCollector.NormalizeRepoPath(pathPart).TrimEnd('/');
        return (normalized, operatorPart, lineRange);
    }

    private static bool OverlapsSlotWindowArithmeticRange(string repositoryRoot, LineRange requestedRange)
    {
        var fullPath = Path.Combine(Path.GetFullPath(repositoryRoot), "src", "Aion", "Internal", "Storage", "SlotWindow.cs");
        if (!File.Exists(fullPath))
            return true;

        var lines = File.ReadAllLines(fullPath);
        int? startLine = null;
        int? endLine = null;

        for (var i = 0; i < lines.Length; i++)
        {
            var trimmed = lines[i].Trim();
            if (startLine is null && trimmed.Contains("SlotWindow<T> Combine<TOp>(", StringComparison.Ordinal))
                startLine = i + 1;
            else if (startLine is not null && trimmed.Contains("SlotWindow<T> Transform<TOp>(", StringComparison.Ordinal))
                endLine = Math.Min(lines.Length, i + 40);
        }

        if (startLine is not int start)
            return true;

        var arithmeticEnd = endLine ?? Math.Min(lines.Length, start + 120);
        return requestedRange.Start <= arithmeticEnd && requestedRange.End >= start;
    }

    private static bool MatchesRequestedOperator(string canonicalName, HashSet<string> requested)
    {
        var bareName = canonicalName.EndsWith("<T>", StringComparison.Ordinal)
            ? canonicalName[..^3]
            : canonicalName;
        return requested.Contains(canonicalName) || requested.Contains(bareName);
    }

    private static bool TryResolveOperatorSpan(
        string sourceText,
        string operatorName,
        out StrykerOperatorSite? site,
        out string? error)
    {
        var headerMarker = $"struct {operatorName}";
        var headerIndex = sourceText.IndexOf(headerMarker, StringComparison.Ordinal);
        if (headerIndex < 0)
        {
            site = null;
            error = $"Could not locate '{headerMarker}' in {NumericSpanOperationsRepoRelativePath}.";
            return false;
        }

        var openBraceIndex = sourceText.IndexOf('{', headerIndex + headerMarker.Length);
        if (openBraceIndex < 0)
        {
            site = null;
            error = $"Could not locate opening brace for '{operatorName}' in {NumericSpanOperationsRepoRelativePath}.";
            return false;
        }

        var closeBraceIndex = FindMatchingCloseBrace(sourceText, openBraceIndex);
        if (closeBraceIndex < 0)
        {
            site = null;
            error = $"Could not locate closing brace for '{operatorName}' in {NumericSpanOperationsRepoRelativePath}.";
            return false;
        }

        var bodyLength = closeBraceIndex - openBraceIndex + 1;
        var bodySlice = sourceText.Substring(openBraceIndex, bodyLength);

        var scalarMatch = ScalarApplyRegex().Match(bodySlice);
        var vectorMatch = VectorApplyRegex().Match(bodySlice);
        if (!scalarMatch.Success || !vectorMatch.Success)
        {
            site = null;
            error = $"Could not locate both scalar and vector Apply methods in '{operatorName}'.";
            return false;
        }

        var scalarStart = openBraceIndex + scalarMatch.Index;
        var scalarEnd = scalarStart + scalarMatch.Length;
        var vectorStart = openBraceIndex + vectorMatch.Index;
        var vectorEnd = vectorStart + vectorMatch.Length;

        var startOffset = Math.Min(scalarStart, vectorStart);
        var endOffset = Math.Max(scalarEnd, vectorEnd);

        var scalarLine = ComputeOneBasedLine(sourceText, scalarStart);
        var vectorLine = ComputeOneBasedLine(sourceText, vectorStart);
        var startLine = ComputeOneBasedLine(sourceText, startOffset);
        var endLine = ComputeOneBasedLine(sourceText, Math.Max(startOffset, endOffset - 1));

        site = new StrykerOperatorSite(
            FilePath: NumericSpanOperationsCoreRelativePath,
            OperatorName: operatorName,
            StartOffset: startOffset,
            EndOffset: endOffset,
            StartLine: startLine,
            EndLine: endLine,
            ScalarLine: scalarLine,
            VectorLine: vectorLine);
        error = null;
        return true;
    }

    private static int FindMatchingCloseBrace(string text, int openBraceIndex)
    {
        var depth = 0;
        for (var i = openBraceIndex; i < text.Length; i++)
        {
            if (text[i] == '{')
            {
                depth++;
            }
            else if (text[i] == '}')
            {
                depth--;
                if (depth == 0)
                    return i;
            }
        }

        return -1;
    }

    private static int ComputeOneBasedLine(string text, int offset)
    {
        var line = 1;
        var limit = Math.Min(offset, text.Length);
        for (var i = 0; i < limit; i++)
        {
            if (text[i] == '\n')
                line++;
        }

        return line;
    }

    private static void AddUnique(List<string> list, string value)
    {
        if (!list.Contains(value, StringComparer.OrdinalIgnoreCase))
            list.Add(value);
    }

    [GeneratedRegex(@"^(?<start>\d+)(?:-(?<end>\d+))?$", RegexOptions.CultureInvariant)]
    private static partial Regex NumericLineRangeRegex();

    [GeneratedRegex(@"public\s+T\s+Apply\s*\(\s*T\s+[^)]+\)\s*=>\s*[^;]+;", RegexOptions.CultureInvariant)]
    private static partial Regex ScalarApplyRegex();

    [GeneratedRegex(@"public\s+Vector<T>\s+Apply\s*\(\s*Vector<T>\s+[^)]+\)\s*=>\s*[^;]+;", RegexOptions.CultureInvariant)]
    private static partial Regex VectorApplyRegex();
}
