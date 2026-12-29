using System.Numerics;

namespace Chrono.TimeSeries;

/// <summary>Pointwise arithmetic on matching periods. Inputs are never modified.</summary>
public static partial class TimeSeriesMath
{
    /// <summary>Adds corresponding values using the specified missing value policy.</summary>
    public static TimeSeries<T> Add<T>(TimeSeries<T> left, TimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection) where T : struct, INumber<T>
        => left.Combine(right, policy, new AddOperator<T>());

    /// <summary>Adds a scalar to each observation, preserving gaps.</summary>
    public static TimeSeries<T> Add<T>(TimeSeries<T> source, T scalar) where T : struct, INumber<T>
        => source.Transform(scalar, new AddOperator<T>());

    /// <summary>Subtracts corresponding values using the specified missing value policy.</summary>
    public static TimeSeries<T> Subtract<T>(TimeSeries<T> left, TimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection) where T : struct, INumber<T>
        => left.Combine(right, policy, new SubtractOperator<T>());

    /// <summary>Subtracts a scalar from each observation, preserving gaps.</summary>
    public static TimeSeries<T> Subtract<T>(TimeSeries<T> source, T scalar) where T : struct, INumber<T>
        => source.Transform(scalar, new SubtractOperator<T>());

    /// <summary>Multiplies corresponding values using the specified missing value policy.</summary>
    public static TimeSeries<T> Multiply<T>(TimeSeries<T> left, TimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection) where T : struct, INumber<T>
        => left.Combine(right, policy, new MultiplyOperator<T>());

    /// <summary>Multiplies each observation by a scalar, preserving gaps.</summary>
    public static TimeSeries<T> Multiply<T>(TimeSeries<T> source, T scalar) where T : struct, INumber<T>
        => source.Transform(scalar, new MultiplyOperator<T>());

    /// <summary>Divides corresponding values using the specified missing value policy.</summary>
    public static TimeSeries<T> Divide<T>(TimeSeries<T> left, TimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection) where T : struct, INumber<T>
        => left.Combine(right, policy, new DivideOperator<T>());

    /// <summary>Divides each observation by a scalar, preserving gaps.</summary>
    public static TimeSeries<T> Divide<T>(TimeSeries<T> source, T scalar) where T : struct, INumber<T>
        => source.Transform(scalar, new DivideOperator<T>());
}
