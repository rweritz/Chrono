using System.Numerics;

namespace Chrono.TimeSeries.NodaTime;

public sealed partial class NodaStepwiseTimeSeries<T>
{
    /// <summary>Combines values on the intersection of the two series.</summary>
    public static NodaStepwiseTimeSeries<T> operator +(NodaStepwiseTimeSeries<T> left, NodaStepwiseTimeSeries<T> right) =>
        NodaTimeSeriesMath.Add(left, right);

    /// <summary>Transforms all covered slots.</summary>
    public static NodaStepwiseTimeSeries<T> operator +(NodaStepwiseTimeSeries<T> source, T scalar) =>
        NodaTimeSeriesMath.Add(source, scalar);

    /// <summary>Combines values on the intersection of the two series.</summary>
    public static NodaTimeSeries<T> operator +(NodaStepwiseTimeSeries<T> left, NodaTimeSeries<T> right) =>
        NodaTimeSeriesMath.Add(left, right);

    /// <summary>Combines values on the intersection of the two series.</summary>
    public static NodaTimeSeries<T> operator +(NodaTimeSeries<T> left, NodaStepwiseTimeSeries<T> right) =>
        NodaTimeSeriesMath.Add(left, right);

    /// <summary>Combines values on the intersection of the two series.</summary>
    public static NodaStepwiseTimeSeries<T> operator -(NodaStepwiseTimeSeries<T> left, NodaStepwiseTimeSeries<T> right) =>
        NodaTimeSeriesMath.Subtract(left, right);

    /// <summary>Transforms all covered slots.</summary>
    public static NodaStepwiseTimeSeries<T> operator -(NodaStepwiseTimeSeries<T> source, T scalar) =>
        NodaTimeSeriesMath.Subtract(source, scalar);

    /// <summary>Combines values on the intersection of the two series.</summary>
    public static NodaTimeSeries<T> operator -(NodaStepwiseTimeSeries<T> left, NodaTimeSeries<T> right) =>
        NodaTimeSeriesMath.Subtract(left, right);

    /// <summary>Combines values on the intersection of the two series.</summary>
    public static NodaTimeSeries<T> operator -(NodaTimeSeries<T> left, NodaStepwiseTimeSeries<T> right) =>
        NodaTimeSeriesMath.Subtract(left, right);

    /// <summary>Combines values on the intersection of the two series.</summary>
    public static NodaStepwiseTimeSeries<T> operator *(NodaStepwiseTimeSeries<T> left, NodaStepwiseTimeSeries<T> right) =>
        NodaTimeSeriesMath.Multiply(left, right);

    /// <summary>Transforms all covered slots.</summary>
    public static NodaStepwiseTimeSeries<T> operator *(NodaStepwiseTimeSeries<T> source, T scalar) =>
        NodaTimeSeriesMath.Multiply(source, scalar);

    /// <summary>Combines values on the intersection of the two series.</summary>
    public static NodaTimeSeries<T> operator *(NodaStepwiseTimeSeries<T> left, NodaTimeSeries<T> right) =>
        NodaTimeSeriesMath.Multiply(left, right);

    /// <summary>Combines values on the intersection of the two series.</summary>
    public static NodaTimeSeries<T> operator *(NodaTimeSeries<T> left, NodaStepwiseTimeSeries<T> right) =>
        NodaTimeSeriesMath.Multiply(left, right);

    /// <summary>Combines values on the intersection of the two series.</summary>
    public static NodaStepwiseTimeSeries<T> operator /(NodaStepwiseTimeSeries<T> left, NodaStepwiseTimeSeries<T> right) =>
        NodaTimeSeriesMath.Divide(left, right);

    /// <summary>Transforms all covered slots.</summary>
    public static NodaStepwiseTimeSeries<T> operator /(NodaStepwiseTimeSeries<T> source, T scalar) =>
        NodaTimeSeriesMath.Divide(source, scalar);

    /// <summary>Combines values on the intersection of the two series.</summary>
    public static NodaTimeSeries<T> operator /(NodaStepwiseTimeSeries<T> left, NodaTimeSeries<T> right) =>
        NodaTimeSeriesMath.Divide(left, right);

    /// <summary>Combines values on the intersection of the two series.</summary>
    public static NodaTimeSeries<T> operator /(NodaTimeSeries<T> left, NodaStepwiseTimeSeries<T> right) =>
        NodaTimeSeriesMath.Divide(left, right);
}

public static partial class NodaTimeSeriesMath
{
    /// <summary>Requires a nonempty contiguous result.</summary>
    public static NodaStepwiseTimeSeries<T> Add<T>(NodaStepwiseTimeSeries<T> left, NodaStepwiseTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection) where T : struct, INumber<T> =>
        new(TimeSeriesMath.Add(left.Source, right.Source, policy));

    /// <summary>Transforms all covered slots.</summary>
    public static NodaStepwiseTimeSeries<T> Add<T>(NodaStepwiseTimeSeries<T> source, T scalar) where T : struct, INumber<T> =>
        new(TimeSeriesMath.Add(source.Source, scalar));

    /// <summary>Combines values, preserving gaps in the result.</summary>
    public static NodaTimeSeries<T> Add<T>(NodaStepwiseTimeSeries<T> left, NodaTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection) where T : struct, INumber<T> =>
        new(TimeSeriesMath.Add(left.Source, right.Source, policy));

    /// <summary>Combines values, preserving gaps in the result.</summary>
    public static NodaTimeSeries<T> Add<T>(NodaTimeSeries<T> left, NodaStepwiseTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection) where T : struct, INumber<T> =>
        new(TimeSeriesMath.Add(left.Source, right.Source, policy));

    /// <summary>Requires a nonempty contiguous result.</summary>
    public static NodaStepwiseTimeSeries<T> Subtract<T>(NodaStepwiseTimeSeries<T> left, NodaStepwiseTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection) where T : struct, INumber<T> =>
        new(TimeSeriesMath.Subtract(left.Source, right.Source, policy));

    /// <summary>Transforms all covered slots.</summary>
    public static NodaStepwiseTimeSeries<T> Subtract<T>(NodaStepwiseTimeSeries<T> source, T scalar) where T : struct, INumber<T> =>
        new(TimeSeriesMath.Subtract(source.Source, scalar));

    /// <summary>Combines values, preserving gaps in the result.</summary>
    public static NodaTimeSeries<T> Subtract<T>(NodaStepwiseTimeSeries<T> left, NodaTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection) where T : struct, INumber<T> =>
        new(TimeSeriesMath.Subtract(left.Source, right.Source, policy));

    /// <summary>Combines values, preserving gaps in the result.</summary>
    public static NodaTimeSeries<T> Subtract<T>(NodaTimeSeries<T> left, NodaStepwiseTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection) where T : struct, INumber<T> =>
        new(TimeSeriesMath.Subtract(left.Source, right.Source, policy));

    /// <summary>Requires a nonempty contiguous result.</summary>
    public static NodaStepwiseTimeSeries<T> Multiply<T>(NodaStepwiseTimeSeries<T> left, NodaStepwiseTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection) where T : struct, INumber<T> =>
        new(TimeSeriesMath.Multiply(left.Source, right.Source, policy));

    /// <summary>Transforms all covered slots.</summary>
    public static NodaStepwiseTimeSeries<T> Multiply<T>(NodaStepwiseTimeSeries<T> source, T scalar) where T : struct, INumber<T> =>
        new(TimeSeriesMath.Multiply(source.Source, scalar));

    /// <summary>Combines values, preserving gaps in the result.</summary>
    public static NodaTimeSeries<T> Multiply<T>(NodaStepwiseTimeSeries<T> left, NodaTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection) where T : struct, INumber<T> =>
        new(TimeSeriesMath.Multiply(left.Source, right.Source, policy));

    /// <summary>Combines values, preserving gaps in the result.</summary>
    public static NodaTimeSeries<T> Multiply<T>(NodaTimeSeries<T> left, NodaStepwiseTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection) where T : struct, INumber<T> =>
        new(TimeSeriesMath.Multiply(left.Source, right.Source, policy));

    /// <summary>Requires a nonempty contiguous result.</summary>
    public static NodaStepwiseTimeSeries<T> Divide<T>(NodaStepwiseTimeSeries<T> left, NodaStepwiseTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection) where T : struct, INumber<T> =>
        new(TimeSeriesMath.Divide(left.Source, right.Source, policy));

    /// <summary>Transforms all covered slots.</summary>
    public static NodaStepwiseTimeSeries<T> Divide<T>(NodaStepwiseTimeSeries<T> source, T scalar) where T : struct, INumber<T> =>
        new(TimeSeriesMath.Divide(source.Source, scalar));

    /// <summary>Combines values, preserving gaps in the result.</summary>
    public static NodaTimeSeries<T> Divide<T>(NodaStepwiseTimeSeries<T> left, NodaTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection) where T : struct, INumber<T> =>
        new(TimeSeriesMath.Divide(left.Source, right.Source, policy));

    /// <summary>Combines values, preserving gaps in the result.</summary>
    public static NodaTimeSeries<T> Divide<T>(NodaTimeSeries<T> left, NodaStepwiseTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection) where T : struct, INumber<T> =>
        new(TimeSeriesMath.Divide(left.Source, right.Source, policy));
}
