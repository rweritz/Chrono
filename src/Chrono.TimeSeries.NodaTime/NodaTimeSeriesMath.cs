using System.Numerics;

namespace Chrono.TimeSeries.NodaTime;

/// <summary>Pointwise arithmetic on matching periods. Inputs are never modified.</summary>
public static partial class NodaTimeSeriesMath
{
    /// <summary>Adds corresponding values using the specified missing value policy.</summary>
    public static NodaTimeSeries<T> Add<T>(NodaTimeSeries<T> left, NodaTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection) where T : struct, INumber<T>
        => new(TimeSeriesMath.Add(left.Source, right.Source, policy));

    /// <summary>Adds a scalar to each observation, preserving gaps.</summary>
    public static NodaTimeSeries<T> Add<T>(NodaTimeSeries<T> source, T scalar) where T : struct, INumber<T>
        => new(TimeSeriesMath.Add(source.Source, scalar));

    /// <summary>Subtracts corresponding values using the specified missing value policy.</summary>
    public static NodaTimeSeries<T> Subtract<T>(NodaTimeSeries<T> left, NodaTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection) where T : struct, INumber<T>
        => new(TimeSeriesMath.Subtract(left.Source, right.Source, policy));

    /// <summary>Subtracts a scalar from each observation, preserving gaps.</summary>
    public static NodaTimeSeries<T> Subtract<T>(NodaTimeSeries<T> source, T scalar) where T : struct, INumber<T>
        => new(TimeSeriesMath.Subtract(source.Source, scalar));

    /// <summary>Multiplies corresponding values using the specified missing value policy.</summary>
    public static NodaTimeSeries<T> Multiply<T>(NodaTimeSeries<T> left, NodaTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection) where T : struct, INumber<T>
        => new(TimeSeriesMath.Multiply(left.Source, right.Source, policy));

    /// <summary>Multiplies each observation by a scalar, preserving gaps.</summary>
    public static NodaTimeSeries<T> Multiply<T>(NodaTimeSeries<T> source, T scalar) where T : struct, INumber<T>
        => new(TimeSeriesMath.Multiply(source.Source, scalar));

    /// <summary>Divides corresponding values using the specified missing value policy.</summary>
    public static NodaTimeSeries<T> Divide<T>(NodaTimeSeries<T> left, NodaTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection) where T : struct, INumber<T>
        => new(TimeSeriesMath.Divide(left.Source, right.Source, policy));

    /// <summary>Divides each observation by a scalar, preserving gaps.</summary>
    public static NodaTimeSeries<T> Divide<T>(NodaTimeSeries<T> source, T scalar) where T : struct, INumber<T>
        => new(TimeSeriesMath.Divide(source.Source, scalar));
}
