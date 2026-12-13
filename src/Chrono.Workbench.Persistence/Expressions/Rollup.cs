using Chrono.TimeSeries;

namespace Chrono.Workbench.Persistence;

public sealed record DisplayRollup(string Function, string Period);

internal sealed record Rollup(string Function, int Operand, Period Target) : Expression
{
    internal static bool IsFunction(string name) => name is "sum" or "average" or "min" or "max" or "count";

    internal static Period TargetPeriod(string literal) => literal switch
    {
        "5m" => Period.FiveMinutes,
        "15m" => Period.QuaterHour,
        "30m" => Period.HalfHour,
        "1h" => Period.Hour,
        "12h" => Period.HalfDay,
        "1d" => Period.Day,
        "1w" => Period.Week,
        "1mo" => Period.Month,
        "3mo" => Period.QuaterYear,
        "6mo" => Period.HalfYear,
        "1y" => Period.Year,
        _ => Period.NonStandard
    };

    internal static bool Supports(string period, string alignment, Period target)
    {
        if (alignment != "UTC" || !Enum.TryParse<Period>(period, out var input))
            return false;

        // Both branches share the sub-day path. Weeks never nest in calendar months.
        while (input != Period.NonStandard)
        {
            input = input switch
            {
                Period.FiveMinutes => Period.QuaterHour,
                Period.QuaterHour => Period.HalfHour,
                Period.HalfHour => Period.Hour,
                Period.Hour => Period.HalfDay,
                Period.HalfDay => Period.Day,
                Period.Day => target == Period.Week ? Period.Week : Period.Month,
                Period.Month => Period.QuaterYear,
                Period.QuaterYear => Period.HalfYear,
                Period.HalfYear => Period.Year,
                _ => Period.NonStandard
            };
            if (input == target && input != Period.NonStandard)
                return true;
        }
        return false;
    }

    // Both ends round up. This excludes a bucket starting before 'from' and
    // includes all contributions to the last bucket starting before 'to'.
    internal static DateTime? Boundary(DateTime? bound, Period period, bool exclusive = false)
    {
        if (bound is null || period == Period.NonStandard)
            return bound;
        var floor = PeriodGeometry.FloorToBucket(bound.Value, period);
        if (!exclusive && floor.UtcDateTime == bound)
            return bound;
        try
        {
            return PeriodGeometry.AddPeriods(floor, period).UtcDateTime;
        }
        catch (ArgumentOutOfRangeException)
        {
            return null; // No more bucket starts in the representable range.
        }
    }
}

// One accumulator per active expression or display column, including when a
// bucket spans many input pages. Only present values reach Add.
internal sealed class Bucket(string function, int offset)
{
    private double _value;
    private int _count;

    internal void Add(double value, DateTime at)
    {
        _value = function switch
        {
            "sum" or "average" => _value + value,
            "count" => _count + 1,
            "min" => _count == 0 ? value : Math.Min(_value, value),
            "max" => _count == 0 ? value : Math.Max(_value, value),
            _ => throw new InvalidOperationException()
        };
        if (!double.IsFinite(_value))
            throw new FormulaException(new("Roll-up produced a non-finite value.", offset, function.Length, at));
        _count++;
    }

    internal double? Finish()
    {
        if (_count == 0)
            return null;
        double result = function == "average" ? _value / _count : _value;
        _value = 0;
        _count = 0;
        return result == 0 ? 0 : result;
    }
}
