using System.Globalization;

namespace Aion.Verify.Selection;

public sealed record WeeklyRotationSlot(
    int Index,
    string Name,
    string Description,
    IReadOnlyList<string> MutatoTargets,
    IReadOnlyList<string> StrykerTargets)
{
    public bool RunsStryker => StrykerTargets.Count > 0;
}

public sealed record WeeklyRotationSelection(
    WeeklyRotationSlot Slot,
    int IsoYear,
    int IsoWeek,
    bool WasExplicitOverride)
{
    public string IsoWeekLabel => $"{IsoYear:D4}-W{IsoWeek:D2}";
}

public static class WeeklyRotationCatalog
{
    public static IReadOnlyList<WeeklyRotationSlot> Slots { get; } =
    [
        new WeeklyRotationSlot(
            Index: 0,
            Name: "storage-window",
            Description: "Regular storage windows, 64-slot presence bitsets, and adaptive block compaction.",
            MutatoTargets:
            [
                "src/Aion/Internal/Storage/SlotWindow.cs",
                "src/Aion/Internal/Storage/AdaptiveWindow.cs",
                "src/Aion/Internal/Storage/AdaptiveBlock.cs"
            ],
            StrykerTargets: []),
        new WeeklyRotationSlot(
            Index: 1,
            Name: "storage-arithmetic",
            Description: "Cross-profile storage arithmetic, generic INumber<T> scalar/vector operators, and sorted-array math (Mutato + Stryker.NET).",
            MutatoTargets:
            [
                "src/Aion/Internal/Storage/AdaptiveWindow.Operations.cs",
                "src/Aion/Internal/Operations/NumericSpanOperations.cs",
                "src/Aion/Internal/Operations/SortedArrayMath.cs",
                "src/Aion/TimeSeriesMath.cs"
            ],
            StrykerTargets:
            [
                "src/Aion/Internal/Operations/NumericSpanOperations.cs"
            ]),
        new WeeklyRotationSlot(
            Index: 2,
            Name: "aggregation-geometry",
            Description: "Canonical UTC period geometry, zoned aggregation plans, and roll-up aggregators.",
            MutatoTargets:
            [
                "src/Aion/PeriodGeometry.cs",
                "src/Aion/AggregationPlan.cs",
                "src/Aion/Aggregators.cs",
                "src/Aion/TimeSeriesAggregation.cs"
            ],
            StrykerTargets: []),
        new WeeklyRotationSlot(
            Index: 3,
            Name: "series-generation",
            Description: "Public TimeSeries facade and deterministic synthetic time-series generation strategies.",
            MutatoTargets:
            [
                "src/Aion/TimeSeries.cs",
                "src/Aion/Internal/Generation/GenerationComposition.cs",
                "src/Aion/Internal/Generation/GenerationGrid.cs",
                "src/Aion/Internal/Generation/GeneratorStrategies.cs"
            ],
            StrykerTargets: [])
    ];

    public static bool TryResolve(
        string? explicitSlot,
        DateTimeOffset utcDate,
        out WeeklyRotationSelection? selection,
        out string? error)
    {
        var utc = utcDate.UtcDateTime;
        var isoYear = ISOWeek.GetYear(utc);
        var isoWeek = ISOWeek.GetWeekOfYear(utc);

        if (string.IsNullOrWhiteSpace(explicitSlot))
        {
            var autoIndex = (isoWeek - 1) % Slots.Count;
            selection = new WeeklyRotationSelection(Slots[autoIndex], isoYear, isoWeek, WasExplicitOverride: false);
            error = null;
            return true;
        }

        var trimmed = explicitSlot.Trim();
        if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
        {
            if (index >= 0 && index < Slots.Count)
            {
                selection = new WeeklyRotationSelection(Slots[index], isoYear, isoWeek, WasExplicitOverride: true);
                error = null;
                return true;
            }
        }
        else
        {
            foreach (var slot in Slots)
            {
                if (slot.Name.Equals(trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    selection = new WeeklyRotationSelection(slot, isoYear, isoWeek, WasExplicitOverride: true);
                    error = null;
                    return true;
                }
            }
        }

        var validList = string.Join(", ", Slots.Select(s => $"{s.Index}={s.Name}"));
        selection = null;
        error = $"Unknown weekly rotation slot '{explicitSlot}'. Valid slots: {validList}.";
        return false;
    }
}
