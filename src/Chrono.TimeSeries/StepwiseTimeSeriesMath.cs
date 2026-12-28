using System.Numerics;

namespace Chrono.TimeSeries;

public sealed partial class StepwiseTimeSeries<T>
{
    /// <summary>Combines values on the intersection of the two series.</summary>
    public static StepwiseTimeSeries<T> operator +(StepwiseTimeSeries<T> left, StepwiseTimeSeries<T> right) =>
        TimeSeriesMath.Add(left, right);

    /// <summary>Transforms all covered slots.</summary>
    public static StepwiseTimeSeries<T> operator +(StepwiseTimeSeries<T> source, T scalar) =>
        TimeSeriesMath.Add(source, scalar);

    /// <summary>Combines values on the intersection of the two series.</summary>
    public static TimeSeries<T> operator +(StepwiseTimeSeries<T> left, TimeSeries<T> right) =>
        TimeSeriesMath.Add(left, right);

    /// <summary>Combines values on the intersection of the two series.</summary>
    public static TimeSeries<T> operator +(TimeSeries<T> left, StepwiseTimeSeries<T> right) =>
        TimeSeriesMath.Add(left, right);

    /// <summary>Combines values on the intersection of the two series.</summary>
    public static StepwiseTimeSeries<T> operator -(StepwiseTimeSeries<T> left, StepwiseTimeSeries<T> right) =>
        TimeSeriesMath.Subtract(left, right);

    /// <summary>Transforms all covered slots.</summary>
    public static StepwiseTimeSeries<T> operator -(StepwiseTimeSeries<T> source, T scalar) =>
        TimeSeriesMath.Subtract(source, scalar);

    /// <summary>Combines values on the intersection of the two series.</summary>
    public static TimeSeries<T> operator -(StepwiseTimeSeries<T> left, TimeSeries<T> right) =>
        TimeSeriesMath.Subtract(left, right);

    /// <summary>Combines values on the intersection of the two series.</summary>
    public static TimeSeries<T> operator -(TimeSeries<T> left, StepwiseTimeSeries<T> right) =>
        TimeSeriesMath.Subtract(left, right);

    /// <summary>Combines values on the intersection of the two series.</summary>
    public static StepwiseTimeSeries<T> operator *(StepwiseTimeSeries<T> left, StepwiseTimeSeries<T> right) =>
        TimeSeriesMath.Multiply(left, right);

    /// <summary>Transforms all covered slots.</summary>
    public static StepwiseTimeSeries<T> operator *(StepwiseTimeSeries<T> source, T scalar) =>
        TimeSeriesMath.Multiply(source, scalar);

    /// <summary>Combines values on the intersection of the two series.</summary>
    public static TimeSeries<T> operator *(StepwiseTimeSeries<T> left, TimeSeries<T> right) =>
        TimeSeriesMath.Multiply(left, right);

    /// <summary>Combines values on the intersection of the two series.</summary>
    public static TimeSeries<T> operator *(TimeSeries<T> left, StepwiseTimeSeries<T> right) =>
        TimeSeriesMath.Multiply(left, right);

    /// <summary>Combines values on the intersection of the two series.</summary>
    public static StepwiseTimeSeries<T> operator /(StepwiseTimeSeries<T> left, StepwiseTimeSeries<T> right) =>
        TimeSeriesMath.Divide(left, right);

    /// <summary>Transforms all covered slots.</summary>
    public static StepwiseTimeSeries<T> operator /(StepwiseTimeSeries<T> source, T scalar) =>
        TimeSeriesMath.Divide(source, scalar);

    /// <summary>Combines values on the intersection of the two series.</summary>
    public static TimeSeries<T> operator /(StepwiseTimeSeries<T> left, TimeSeries<T> right) =>
        TimeSeriesMath.Divide(left, right);

    /// <summary>Combines values on the intersection of the two series.</summary>
    public static TimeSeries<T> operator /(TimeSeries<T> left, StepwiseTimeSeries<T> right) =>
        TimeSeriesMath.Divide(left, right);
}

public static partial class TimeSeriesMath
{
    /// <summary>Requires a nonempty contiguous result.</summary>
    public static StepwiseTimeSeries<T> Add<T>(StepwiseTimeSeries<T> left, StepwiseTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection) where T : struct, INumber<T> =>
        StepwiseTimeSeries<T>.FromResult(TimeSeriesMath.Add(left.Storage, right.Storage, policy));

    /// <summary>Transforms all covered slots.</summary>
    public static StepwiseTimeSeries<T> Add<T>(StepwiseTimeSeries<T> source, T scalar) where T : struct, INumber<T> =>
        StepwiseTimeSeries<T>.FromResult(TimeSeriesMath.Add(source.Storage, scalar));

    /// <summary>Combines values, preserving gaps in the result.</summary>
    public static TimeSeries<T> Add<T>(StepwiseTimeSeries<T> left, TimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection) where T : struct, INumber<T> =>
        TimeSeriesMath.Add(left.Storage, right, policy);

    /// <summary>Combines values, preserving gaps in the result.</summary>
    public static TimeSeries<T> Add<T>(TimeSeries<T> left, StepwiseTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection) where T : struct, INumber<T> =>
        TimeSeriesMath.Add(left, right.Storage, policy);

    /// <summary>Requires a nonempty contiguous result.</summary>
    public static StepwiseTimeSeries<T> Subtract<T>(StepwiseTimeSeries<T> left, StepwiseTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection) where T : struct, INumber<T> =>
        StepwiseTimeSeries<T>.FromResult(TimeSeriesMath.Subtract(left.Storage, right.Storage, policy));

    /// <summary>Transforms all covered slots.</summary>
    public static StepwiseTimeSeries<T> Subtract<T>(StepwiseTimeSeries<T> source, T scalar) where T : struct, INumber<T> =>
        StepwiseTimeSeries<T>.FromResult(TimeSeriesMath.Subtract(source.Storage, scalar));

    /// <summary>Combines values, preserving gaps in the result.</summary>
    public static TimeSeries<T> Subtract<T>(StepwiseTimeSeries<T> left, TimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection) where T : struct, INumber<T> =>
        TimeSeriesMath.Subtract(left.Storage, right, policy);

    /// <summary>Combines values, preserving gaps in the result.</summary>
    public static TimeSeries<T> Subtract<T>(TimeSeries<T> left, StepwiseTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection) where T : struct, INumber<T> =>
        TimeSeriesMath.Subtract(left, right.Storage, policy);

    /// <summary>Requires a nonempty contiguous result.</summary>
    public static StepwiseTimeSeries<T> Multiply<T>(StepwiseTimeSeries<T> left, StepwiseTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection) where T : struct, INumber<T> =>
        StepwiseTimeSeries<T>.FromResult(TimeSeriesMath.Multiply(left.Storage, right.Storage, policy));

    /// <summary>Transforms all covered slots.</summary>
    public static StepwiseTimeSeries<T> Multiply<T>(StepwiseTimeSeries<T> source, T scalar) where T : struct, INumber<T> =>
        StepwiseTimeSeries<T>.FromResult(TimeSeriesMath.Multiply(source.Storage, scalar));

    /// <summary>Combines values, preserving gaps in the result.</summary>
    public static TimeSeries<T> Multiply<T>(StepwiseTimeSeries<T> left, TimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection) where T : struct, INumber<T> =>
        TimeSeriesMath.Multiply(left.Storage, right, policy);

    /// <summary>Combines values, preserving gaps in the result.</summary>
    public static TimeSeries<T> Multiply<T>(TimeSeries<T> left, StepwiseTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection) where T : struct, INumber<T> =>
        TimeSeriesMath.Multiply(left, right.Storage, policy);

    /// <summary>Requires a nonempty contiguous result.</summary>
    public static StepwiseTimeSeries<T> Divide<T>(StepwiseTimeSeries<T> left, StepwiseTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection) where T : struct, INumber<T> =>
        StepwiseTimeSeries<T>.FromResult(TimeSeriesMath.Divide(left.Storage, right.Storage, policy));

    /// <summary>Transforms all covered slots.</summary>
    public static StepwiseTimeSeries<T> Divide<T>(StepwiseTimeSeries<T> source, T scalar) where T : struct, INumber<T> =>
        StepwiseTimeSeries<T>.FromResult(TimeSeriesMath.Divide(source.Storage, scalar));

    /// <summary>Combines values, preserving gaps in the result.</summary>
    public static TimeSeries<T> Divide<T>(StepwiseTimeSeries<T> left, TimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection) where T : struct, INumber<T> =>
        TimeSeriesMath.Divide(left.Storage, right, policy);

    /// <summary>Combines values, preserving gaps in the result.</summary>
    public static TimeSeries<T> Divide<T>(TimeSeries<T> left, StepwiseTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection) where T : struct, INumber<T> =>
        TimeSeriesMath.Divide(left, right.Storage, policy);
}
