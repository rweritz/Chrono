using System.Text.RegularExpressions;
using Aion.Verify.Selection;

namespace Aion.Verify.Mutation;

public readonly record struct LineRange(int Start, int End)
{
    public string Format() => Start == End ? $"{Start}" : $"{Start}-{End}";
}

public sealed record MutatoTargetSelection(
    IReadOnlyList<string> MutatoFileFilters,
    IReadOnlyList<string> FollowedFromWrappers,
    IReadOnlyList<string> MissingOperators,
    string ScopeSummary);

public static partial class MutatoTargetResolver
{
    private const string NumericSpanOperationsPath = "src/Aion/Internal/Operations/NumericSpanOperations.cs";
    private const string AdaptiveWindowOperationsPath = "src/Aion/Internal/Storage/AdaptiveWindow.Operations.cs";
    private const string SortedArrayMathPath = "src/Aion/Internal/Operations/SortedArrayMath.cs";
    private const string SlotWindowPath = "src/Aion/Internal/Storage/SlotWindow.cs";

    private const string NumericSpanAddMissingOperator =
        "src/Aion/Internal/Operations/NumericSpanOperations.cs:16-17 AddOperator<T> generic scalar/vector '+' operators are not mutated by Mutato 0.9.15.";

    [GeneratedRegex(@"^(?<start>\d+)(?:-(?<end>\d+))?$", RegexOptions.CultureInvariant)]
    private static partial Regex LineRangeSuffixRegex();

    public static (string Path, LineRange? Range) SplitLineRange(string rawTarget)
    {
        var (path, range, _) = SplitTarget(rawTarget);
        return (path, range);
    }

    public static (string Path, LineRange? Range, string? SymbolFilter) SplitTarget(string rawTarget)
    {
        var trimmed = rawTarget.Trim();
        var searchStart = trimmed.Length >= 2 && trimmed[1] == ':' ? 2 : 0;
        var colonIndex = trimmed.IndexOf(':', searchStart);
        if (colonIndex <= searchStart)
            return (GitChangeCollector.NormalizeRepoPath(trimmed), null, null);

        var path = GitChangeCollector.NormalizeRepoPath(trimmed[..colonIndex]);
        var suffix = trimmed[(colonIndex + 1)..].Trim();
        if (suffix.Length == 0)
            return (path, null, null);

        var match = LineRangeSuffixRegex().Match(suffix);
        if (match.Success)
        {
            var start = int.Parse(match.Groups["start"].Value, System.Globalization.CultureInfo.InvariantCulture);
            var end = match.Groups["end"].Success
                ? int.Parse(match.Groups["end"].Value, System.Globalization.CultureInfo.InvariantCulture)
                : start;
            if (end < start)
                (start, end) = (end, start);

            return (path, new LineRange(start, end), null);
        }

        return (path, null, suffix);
    }

    public static MutatoTargetSelection Resolve(
        string repoRoot,
        IReadOnlyList<string> candidatePaths,
        IReadOnlyDictionary<string, IReadOnlyList<LineRange>>? changedLinesByFile = null)
    {
        ArgumentNullException.ThrowIfNull(repoRoot);
        ArgumentNullException.ThrowIfNull(candidatePaths);

        var filters = new List<string>();
        var filterSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var followedFromWrappers = new List<string>();
        var missingOperators = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var resolvedBasePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddFilter(string repoRelativePath, LineRange? range = null)
        {
            var normalized = GitChangeCollector.NormalizeRepoPath(repoRelativePath);
            if (!IsEligibleCoreSourceFile(normalized))
                return;

            var fullPath = Path.Combine(repoRoot, normalized.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(fullPath))
                return;

            var formatted = range is LineRange r ? $"{normalized}:{r.Format()}" : normalized;
            if (filterSet.Add(formatted))
                filters.Add(formatted);

            resolvedBasePaths.Add(normalized);
        }

        foreach (var rawCandidate in candidatePaths)
        {
            if (string.IsNullOrWhiteSpace(rawCandidate))
                continue;

            var (basePath, explicitRange, symbolFilter) = SplitTarget(rawCandidate);
            if (!IsEligibleCoreSourceFile(basePath))
                continue;

            if (explicitRange is LineRange range)
            {
                AddFilter(basePath, range);
                continue;
            }

            if (!string.IsNullOrWhiteSpace(symbolFilter))
            {
                var symbolRange = TryFindTypeDeclarationLineRange(repoRoot, basePath, symbolFilter);
                AddFilter(basePath, symbolRange);
                continue;
            }

            if (TryExpandDelegatingWrapper(repoRoot, basePath, AddFilter, out var wrapperNote))
            {
                if (!string.IsNullOrWhiteSpace(wrapperNote))
                    followedFromWrappers.Add(wrapperNote);
                continue;
            }

            if (changedLinesByFile is not null &&
                changedLinesByFile.TryGetValue(basePath, out var changedRanges) &&
                changedRanges.Count > 0)
            {
                foreach (var narrowed in MergeNearbyRanges(changedRanges, contextLines: 4))
                    AddFilter(basePath, narrowed);
            }
            else
            {
                AddFilter(basePath);
            }
        }

        if (resolvedBasePaths.Contains(NumericSpanOperationsPath))
            missingOperators.Add(NumericSpanAddMissingOperator);

        var summary = filters.Count == 0
            ? "No Core C# targets in scope for Mutato."
            : $"{filters.Count} Core target {(filters.Count == 1 ? "filter" : "filters")}: {string.Join(", ", filters)}";

        return new MutatoTargetSelection(
            MutatoFileFilters: filters,
            FollowedFromWrappers: followedFromWrappers,
            MissingOperators: missingOperators.OrderBy(m => m, StringComparer.OrdinalIgnoreCase).ToArray(),
            ScopeSummary: summary);
    }

    private static bool TryExpandDelegatingWrapper(
        string repoRoot,
        string basePath,
        Action<string, LineRange?> addFilter,
        out string? note)
    {
        if (basePath.Equals("src/Aion/TimeSeriesMath.cs", StringComparison.OrdinalIgnoreCase))
        {
            var slotWindowArithmetic = FindSlotWindowArithmeticRange(repoRoot);
            addFilter(NumericSpanOperationsPath, null);
            addFilter(AdaptiveWindowOperationsPath, null);
            addFilter(SortedArrayMathPath, null);
            addFilter(SlotWindowPath, slotWindowArithmetic);
            note = "Followed delegating wrapper src/Aion/TimeSeriesMath.cs -> NumericSpanOperations.cs, AdaptiveWindow.Operations.cs, SortedArrayMath.cs, SlotWindow.cs (Combine/Transform).";
            return true;
        }

        if (basePath.Equals("src/Aion/TimeSeries.cs", StringComparison.OrdinalIgnoreCase))
        {
            var slotWindowArithmetic = FindSlotWindowArithmeticRange(repoRoot);
            addFilter(basePath, null);
            addFilter(NumericSpanOperationsPath, null);
            addFilter(AdaptiveWindowOperationsPath, null);
            addFilter(SortedArrayMathPath, null);
            addFilter(SlotWindowPath, slotWindowArithmetic);
            note = "Followed delegating operator overloads in src/Aion/TimeSeries.cs -> NumericSpanOperations.cs, AdaptiveWindow.Operations.cs, SortedArrayMath.cs, SlotWindow.cs (Combine/Transform).";
            return true;
        }

        if (basePath.Equals("src/Aion/TimeSeries.Metadata.cs", StringComparison.OrdinalIgnoreCase))
        {
            addFilter("src/Aion/Internal/MetadataViews.cs", null);
            addFilter(NumericSpanOperationsPath, null);
            note = "Followed delegating wrapper src/Aion/TimeSeries.Metadata.cs -> Internal/MetadataViews.cs, NumericSpanOperations.cs.";
            return true;
        }

        if (basePath.Equals("src/Aion/TimeSeriesAggregation.cs", StringComparison.OrdinalIgnoreCase))
        {
            addFilter(basePath, null);
            addFilter("src/Aion/Aggregators.cs", null);
            addFilter("src/Aion/AggregationPlan.cs", null);
            note = "Followed delegating wrapper src/Aion/TimeSeriesAggregation.cs -> Aggregators.cs, AggregationPlan.cs.";
            return true;
        }

        if (basePath.Equals("src/Aion/TimeSeriesGenerator.cs", StringComparison.OrdinalIgnoreCase))
        {
            addFilter("src/Aion/TimeSeriesGeneratorBuilder.cs", null);
            addFilter("src/Aion/BoundedStepwiseTimeSeriesGeneratorBuilder.cs", null);
            addFilter("src/Aion/Internal/Generation/GeneratorStrategies.cs", null);
            note = "Followed delegating wrapper src/Aion/TimeSeriesGenerator.cs -> TimeSeriesGeneratorBuilder.cs, BoundedStepwiseTimeSeriesGeneratorBuilder.cs, Internal/Generation/GeneratorStrategies.cs.";
            return true;
        }

        note = null;
        return false;
    }

    private static LineRange? FindSlotWindowArithmeticRange(string repoRoot)
    {
        var fullPath = Path.Combine(repoRoot, SlotWindowPath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(fullPath))
            return null;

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

        if (startLine is int start)
            return new LineRange(start, endLine ?? Math.Min(lines.Length, start + 120));

        return null;
    }

    private static IReadOnlyList<LineRange> MergeNearbyRanges(IReadOnlyList<LineRange> ranges, int contextLines)
    {
        var expanded = ranges
            .Select(r => new LineRange(Math.Max(1, r.Start - contextLines), r.End + contextLines))
            .OrderBy(r => r.Start)
            .ToList();

        var merged = new List<LineRange>();
        foreach (var range in expanded)
        {
            if (merged.Count == 0)
            {
                merged.Add(range);
                continue;
            }

            var last = merged[^1];
            if (range.Start <= last.End + 1)
                merged[^1] = new LineRange(last.Start, Math.Max(last.End, range.End));
            else
                merged.Add(range);
        }

        return merged;
    }

    private static LineRange? TryFindTypeDeclarationLineRange(string repoRoot, string repoRelativePath, string symbolFilter)
    {
        var fullPath = Path.Combine(repoRoot, repoRelativePath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(fullPath))
            return null;

        string[] lines;
        try
        {
            lines = File.ReadAllLines(fullPath);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }

        var bareSymbol = symbolFilter.Trim();
        var genericIndex = bareSymbol.IndexOf('<');
        if (genericIndex > 0)
            bareSymbol = bareSymbol[..genericIndex].Trim();

        if (bareSymbol.Length == 0)
            return null;

        var pattern = $@"\b(?:struct|class|record|interface)\s+{Regex.Escape(bareSymbol)}(?:\s*<[^>]+>)?\b";
        var regex = new Regex(pattern, RegexOptions.CultureInvariant);

        for (var i = 0; i < lines.Length; i++)
        {
            if (!regex.IsMatch(lines[i]))
                continue;

            var startLine = i + 1;
            var depth = 0;
            var opened = false;
            for (var j = i; j < lines.Length; j++)
            {
                foreach (var ch in lines[j])
                {
                    if (ch == '{')
                    {
                        depth++;
                        opened = true;
                    }
                    else if (ch == '}' && opened)
                    {
                        depth--;
                        if (depth == 0)
                            return new LineRange(startLine, j + 1);
                    }
                }
            }

            return new LineRange(startLine, startLine);
        }

        return null;
    }

    private static bool IsEligibleCoreSourceFile(string path) =>
        path.StartsWith("src/Aion/", StringComparison.OrdinalIgnoreCase) &&
        path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) &&
        !path.Contains("/obj/", StringComparison.OrdinalIgnoreCase) &&
        !path.Contains("/bin/", StringComparison.OrdinalIgnoreCase);
}
