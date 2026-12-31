namespace Aion.Formulas;

internal sealed record Rollup(string Function, int Operand, Granularity Target) : Expression;

/// <summary>Formula rollup syntax and granularity rules, also usable for display aggregations.</summary>
public static class FormulaRollups
{
    /// <summary>Parses a case-sensitive rollup function name.</summary>
    public static AggregationKind? ParseFunction(string name) => name switch
    {
        "sum" => AggregationKind.Sum,
        "average" => AggregationKind.Average,
        "min" => AggregationKind.Min,
        "max" => AggregationKind.Max,
        "count" => AggregationKind.Count,
        _ => null
    };

    /// <summary>Returns NonStandard for unsupported granularity literals.</summary>
    public static Granularity TargetGranularity(string literal) => literal switch
    {
        "5m" => Granularity.FiveMinutes,
        "15m" => Granularity.QuaterHour,
        "30m" => Granularity.HalfHour,
        "1h" => Granularity.Hour,
        "12h" => Granularity.HalfDay,
        "1d" => Granularity.Day,
        "1w" => Granularity.Week,
        "1mo" => Granularity.Month,
        "3mo" => Granularity.QuaterYear,
        "6mo" => Granularity.HalfYear,
        "1y" => Granularity.Year,
        _ => Granularity.NonStandard
    };

    /// <summary>Whether the target is strictly coarser and shares the input UTC grid.</summary>
    public static bool Supports(Granularity input, Granularity target)
    {
        // Both branches share the sub-day path. Weeks never nest in calendar months.
        while (input != Granularity.NonStandard)
        {
            input = input switch
            {
                Granularity.FiveMinutes => Granularity.QuaterHour,
                Granularity.QuaterHour => Granularity.HalfHour,
                Granularity.HalfHour => Granularity.Hour,
                Granularity.Hour => Granularity.HalfDay,
                Granularity.HalfDay => Granularity.Day,
                Granularity.Day => target == Granularity.Week ? Granularity.Week : Granularity.Month,
                Granularity.Month => Granularity.QuaterYear,
                Granularity.QuaterYear => Granularity.HalfYear,
                Granularity.HalfYear => Granularity.Year,
                _ => Granularity.NonStandard
            };
            if (input == target && input != Granularity.NonStandard)
                return true;
        }
        return false;
    }

    /// <summary>Rounds a UTC window bound up to the next bucket start. An exclusive cursor
    /// advances even if aligned. Null indicates an unbounded or unrepresentable result.</summary>
    public static DateTime? Boundary(DateTime? bound, Granularity granularity, bool exclusive = false)
    {
        if (bound is null || granularity == Granularity.NonStandard)
            return bound;
        var floor = GranularityGrid.FloorToBucket(bound.Value, granularity);
        if (!exclusive && floor.UtcDateTime == bound)
            return bound;
        try
        {
            return GranularityGrid.AddIntervals(floor, granularity).UtcDateTime;
        }
        catch (ArgumentOutOfRangeException)
        {
            return null; // No more bucket starts in the representable range.
        }
    }
}

/// <summary>Accumulates present values across input pages for a single rollup bucket.</summary>
public sealed class RollupAccumulator
{
    private readonly AggregationKind _kind;
    private readonly int _offset;
    private readonly int _length;

    /// <summary>Creates an empty accumulator for a formula function.</summary>
    public RollupAccumulator(string function) : this(function, 0) { }

    internal RollupAccumulator(string function, int offset)
    {
        _kind = FormulaRollups.ParseFunction(function)
            ?? throw new ArgumentException("Unknown rollup function.", nameof(function));
        _offset = offset;
        _length = function.Length;
    }

    private double _value;
    private int _count;

    /// <summary>Adds a value, reporting overflow at the contributing UTC timestamp.</summary>
    public void Add(double value, DateTime at)
    {
        _value = _kind switch
        {
            AggregationKind.Sum or AggregationKind.Average => _value + value,
            AggregationKind.Count => _count + 1,
            AggregationKind.Min => _count == 0 ? value : Math.Min(_value, value),
            AggregationKind.Max => _count == 0 ? value : Math.Max(_value, value),
            _ => throw new InvalidOperationException()
        };
        if (!double.IsFinite(_value))
            throw new FormulaException(new("Roll-up produced a non-finite value.", _offset, _length, at));
        _count++;
    }

    /// <summary>Returns null for an empty bucket and resets for the next bucket.</summary>
    public double? Finish()
    {
        if (_count == 0)
            return null;
        double result = _kind == AggregationKind.Average ? _value / _count : _value;
        _value = 0;
        _count = 0;
        return result == 0 ? 0 : result;
    }
}
