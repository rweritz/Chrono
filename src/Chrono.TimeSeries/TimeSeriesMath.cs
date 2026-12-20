using System.Numerics;

namespace Chrono.TimeSeries;

public static class TimeSeriesMath
{
    public static IReadOnlySparseTimeSeries<T> Add<T>(
        IReadOnlySparseTimeSeries<T> left,
        IReadOnlySparseTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparse(left, right, policy, new AddOperator<T>());
    }

    public static bool TryAddAsDynamicSlotTimeSeries<T>(
        IReadOnlyTimeSeries<T> left,
        IReadOnlyTimeSeries<T> right,
        out DynamicSlotTimeSeries<T>? result,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
        => TryBinaryAsSparseTarget(left, right, policy, TimeSeriesResultTarget.DynamicSlot,
            new AddOperator<T>(), out result);

    public static bool TryAddAsFixedSlotTimeSeries<T>(
        IReadOnlyTimeSeries<T> left,
        IReadOnlyTimeSeries<T> right,
        out FixedSlotTimeSeries<T>? result,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
        => TryBinaryAsSparseTarget(left, right, policy, TimeSeriesResultTarget.FixedSlot,
            new AddOperator<T>(), out result);

    public static bool TryAddAsBoundedStepwiseTimeSeries<T>(
        IReadOnlyTimeSeries<T> left,
        IReadOnlyTimeSeries<T> right,
        out StepwiseTimeSeries<T>? result,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
        => TryBinaryAsBoundedStepwiseTarget(left, right, policy, new AddOperator<T>(), out result);

    public static IReadOnlySparseTimeSeries<T> Subtract<T>(
        IReadOnlySparseTimeSeries<T> left,
        IReadOnlySparseTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparse(left, right, policy, new SubtractOperator<T>());
    }

    public static bool TrySubtractAsFixedSlotTimeSeries<T>(
        IReadOnlyTimeSeries<T> left,
        IReadOnlyTimeSeries<T> right,
        out FixedSlotTimeSeries<T>? result,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
        => TryBinaryAsSparseTarget(left, right, policy, TimeSeriesResultTarget.FixedSlot,
            new SubtractOperator<T>(), out result);

    public static bool TrySubtractAsDynamicSlotTimeSeries<T>(
        IReadOnlyTimeSeries<T> left,
        IReadOnlyTimeSeries<T> right,
        out DynamicSlotTimeSeries<T>? result,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
        => TryBinaryAsSparseTarget(left, right, policy, TimeSeriesResultTarget.DynamicSlot,
            new SubtractOperator<T>(), out result);

    public static bool TrySubtractAsBoundedStepwiseTimeSeries<T>(
        IReadOnlyTimeSeries<T> left,
        IReadOnlyTimeSeries<T> right,
        out StepwiseTimeSeries<T>? result,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
        => TryBinaryAsBoundedStepwiseTarget(left, right, policy, new SubtractOperator<T>(), out result);

    public static IReadOnlySparseTimeSeries<T> Subtract<T>(
        IReadOnlySparseTimeSeries<T> left,
        IBoundedStepwiseTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparseWithBoundedStepwise(left, right, policy, new SubtractOperator<T>());
    }

    public static IReadOnlySparseTimeSeries<T> Subtract<T>(
        IBoundedStepwiseTimeSeries<T> left,
        IReadOnlySparseTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparseWithBoundedStepwise(right, left, policy, new SubtractOperator<T>(), stepwiseFirst: true);
    }

    public static IReadOnlySparseTimeSeries<T> Multiply<T>(
        IReadOnlySparseTimeSeries<T> left,
        IReadOnlySparseTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparse(left, right, policy, new MultiplyOperator<T>());
    }

    public static bool TryMultiplyAsFixedSlotTimeSeries<T>(
        IReadOnlyTimeSeries<T> left,
        IReadOnlyTimeSeries<T> right,
        out FixedSlotTimeSeries<T>? result,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
        => TryBinaryAsSparseTarget(left, right, policy, TimeSeriesResultTarget.FixedSlot,
            new MultiplyOperator<T>(), out result);

    public static bool TryMultiplyAsDynamicSlotTimeSeries<T>(
        IReadOnlyTimeSeries<T> left,
        IReadOnlyTimeSeries<T> right,
        out DynamicSlotTimeSeries<T>? result,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
        => TryBinaryAsSparseTarget(left, right, policy, TimeSeriesResultTarget.DynamicSlot,
            new MultiplyOperator<T>(), out result);

    public static bool TryMultiplyAsBoundedStepwiseTimeSeries<T>(
        IReadOnlyTimeSeries<T> left,
        IReadOnlyTimeSeries<T> right,
        out StepwiseTimeSeries<T>? result,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
        => TryBinaryAsBoundedStepwiseTarget(left, right, policy, new MultiplyOperator<T>(), out result);

    public static IReadOnlySparseTimeSeries<T> Multiply<T>(
        IReadOnlySparseTimeSeries<T> left,
        IBoundedStepwiseTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparseWithBoundedStepwise(left, right, policy, new MultiplyOperator<T>());
    }

    public static IReadOnlySparseTimeSeries<T> Multiply<T>(
        IBoundedStepwiseTimeSeries<T> left,
        IReadOnlySparseTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparseWithBoundedStepwise(right, left, policy, new MultiplyOperator<T>(), stepwiseFirst: true);
    }

    public static IReadOnlySparseTimeSeries<T> Divide<T>(
        IReadOnlySparseTimeSeries<T> left,
        IReadOnlySparseTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparse(left, right, policy, new DivideOperator<T>());
    }

    public static bool TryDivideAsFixedSlotTimeSeries<T>(
        IReadOnlyTimeSeries<T> left,
        IReadOnlyTimeSeries<T> right,
        out FixedSlotTimeSeries<T>? result,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
        => TryBinaryAsSparseTarget(left, right, policy, TimeSeriesResultTarget.FixedSlot,
            new DivideOperator<T>(), out result);

    public static bool TryDivideAsDynamicSlotTimeSeries<T>(
        IReadOnlyTimeSeries<T> left,
        IReadOnlyTimeSeries<T> right,
        out DynamicSlotTimeSeries<T>? result,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
        => TryBinaryAsSparseTarget(left, right, policy, TimeSeriesResultTarget.DynamicSlot,
            new DivideOperator<T>(), out result);

    public static bool TryDivideAsBoundedStepwiseTimeSeries<T>(
        IReadOnlyTimeSeries<T> left,
        IReadOnlyTimeSeries<T> right,
        out StepwiseTimeSeries<T>? result,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
        => TryBinaryAsBoundedStepwiseTarget(left, right, policy, new DivideOperator<T>(), out result);

    public static IReadOnlySparseTimeSeries<T> Divide<T>(
        IReadOnlySparseTimeSeries<T> left,
        IBoundedStepwiseTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparseWithBoundedStepwise(left, right, policy, new DivideOperator<T>());
    }

    public static IReadOnlySparseTimeSeries<T> Divide<T>(
        IBoundedStepwiseTimeSeries<T> left,
        IReadOnlySparseTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparseWithBoundedStepwise(right, left, policy, new DivideOperator<T>(), stepwiseFirst: true);
    }

    public static IReadOnlySparseTimeSeries<T> Multiply<T>(IReadOnlySparseTimeSeries<T> source, T scalar)
        where T : struct, INumber<T>
        => TransformSparseCompatibility(source, new MultiplyOperator<T>(), scalar);

    public static IReadOnlySparseTimeSeries<T> Add<T>(IReadOnlySparseTimeSeries<T> source, T scalar)
        where T : struct, INumber<T>
        => TransformSparseCompatibility(source, new AddOperator<T>(), scalar);

    public static IReadOnlySparseTimeSeries<T> Divide<T>(IReadOnlySparseTimeSeries<T> source, T scalar)
        where T : struct, INumber<T>
        => TransformSparseCompatibility(source, new DivideOperator<T>(), scalar);

    public static IReadOnlySparseTimeSeries<T> Add<T>(
        IReadOnlySparseTimeSeries<T> left,
        IBoundedStepwiseTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparseWithBoundedStepwise(left, right, policy, new AddOperator<T>());
    }

    public static IReadOnlySparseTimeSeries<T> Add<T>(
        IBoundedStepwiseTimeSeries<T> left,
        IReadOnlySparseTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparseWithBoundedStepwise(right, left, policy, new AddOperator<T>(), stepwiseFirst: true);
    }

    public static StepwiseTimeSeries<T> Add<T>(
        IBoundedStepwiseTimeSeries<T> left,
        IBoundedStepwiseTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeStepwise(left, right, policy, new AddOperator<T>());
    }

    public static StepwiseTimeSeries<T> Subtract<T>(
        IBoundedStepwiseTimeSeries<T> left,
        IBoundedStepwiseTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeStepwise(left, right, policy, new SubtractOperator<T>());
    }

    public static StepwiseTimeSeries<T> Multiply<T>(
        IBoundedStepwiseTimeSeries<T> left,
        IBoundedStepwiseTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeStepwise(left, right, policy, new MultiplyOperator<T>());
    }

    public static StepwiseTimeSeries<T> Divide<T>(
        IBoundedStepwiseTimeSeries<T> left,
        IBoundedStepwiseTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeStepwise(left, right, policy, new DivideOperator<T>());
    }

    public static StepwiseTimeSeries<T> Multiply<T>(IBoundedStepwiseTimeSeries<T> source, T scalar)
        where T : struct, INumber<T>
    {
        EnsureCompatibilityAdapter(source, TimeSeriesResultAdapter.BoundedStepwise);
        return TransformStepwise(source, new MultiplyOperator<T>(), scalar);
    }

    public static StepwiseTimeSeries<T> Add<T>(IBoundedStepwiseTimeSeries<T> source, T scalar)
        where T : struct, INumber<T>
    {
        EnsureCompatibilityAdapter(source, TimeSeriesResultAdapter.BoundedStepwise);
        return TransformStepwise(source, new AddOperator<T>(), scalar);
    }

    public static StepwiseTimeSeries<T> Divide<T>(IBoundedStepwiseTimeSeries<T> source, T scalar)
        where T : struct, INumber<T>
    {
        EnsureCompatibilityAdapter(source, TimeSeriesResultAdapter.BoundedStepwise);
        return TransformStepwise(source, new DivideOperator<T>(), scalar);
    }

    public static FixedSlotTimeSeries<T> Add<T>(
        FixedSlotTimeSeries<T> left,
        FixedSlotTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return new(left.Period, left.CombineSlots(right, policy, new AddOperator<T>()));
    }

    public static IReadOnlySparseTimeSeries<T> Add<T>(
        FixedSlotTimeSeries<T> left,
        SortedArrayTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparse(left, right, policy, new AddOperator<T>());
    }

    public static IReadOnlySparseTimeSeries<T> Add<T>(
        SortedArrayTimeSeries<T> left,
        FixedSlotTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparse(left, right, policy, new AddOperator<T>());
    }

    public static IReadOnlySparseTimeSeries<T> Add<T>(
        FixedSlotTimeSeries<T> left,
        DynamicSlotTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparse(left, right, policy, new AddOperator<T>());
    }

    public static IReadOnlySparseTimeSeries<T> Add<T>(
        DynamicSlotTimeSeries<T> left,
        FixedSlotTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparse(left, right, policy, new AddOperator<T>());
    }

    public static IReadOnlySparseTimeSeries<T> Add<T>(
        SortedArrayTimeSeries<T> left,
        DynamicSlotTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparse(left, right, policy, new AddOperator<T>());
    }

    public static IReadOnlySparseTimeSeries<T> Add<T>(
        DynamicSlotTimeSeries<T> left,
        SortedArrayTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparse(left, right, policy, new AddOperator<T>());
    }

    public static FixedSlotTimeSeries<T> Subtract<T>(
        FixedSlotTimeSeries<T> left,
        FixedSlotTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return new(left.Period, left.CombineSlots(right, policy, new SubtractOperator<T>()));
    }

    public static IReadOnlySparseTimeSeries<T> Subtract<T>(
        FixedSlotTimeSeries<T> left,
        SortedArrayTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparse(left, right, policy, new SubtractOperator<T>());
    }

    public static IReadOnlySparseTimeSeries<T> Subtract<T>(
        SortedArrayTimeSeries<T> left,
        FixedSlotTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparse(left, right, policy, new SubtractOperator<T>());
    }

    public static IReadOnlySparseTimeSeries<T> Subtract<T>(
        FixedSlotTimeSeries<T> left,
        DynamicSlotTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparse(left, right, policy, new SubtractOperator<T>());
    }

    public static IReadOnlySparseTimeSeries<T> Subtract<T>(
        DynamicSlotTimeSeries<T> left,
        FixedSlotTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparse(left, right, policy, new SubtractOperator<T>());
    }

    public static IReadOnlySparseTimeSeries<T> Subtract<T>(
        SortedArrayTimeSeries<T> left,
        DynamicSlotTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparse(left, right, policy, new SubtractOperator<T>());
    }

    public static IReadOnlySparseTimeSeries<T> Subtract<T>(
        DynamicSlotTimeSeries<T> left,
        SortedArrayTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparse(left, right, policy, new SubtractOperator<T>());
    }

    public static FixedSlotTimeSeries<T> Multiply<T>(
        FixedSlotTimeSeries<T> left,
        FixedSlotTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return new(left.Period, left.CombineSlots(right, policy, new MultiplyOperator<T>()));
    }

    public static IReadOnlySparseTimeSeries<T> Multiply<T>(
        FixedSlotTimeSeries<T> left,
        SortedArrayTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparse(left, right, policy, new MultiplyOperator<T>());
    }

    public static IReadOnlySparseTimeSeries<T> Multiply<T>(
        SortedArrayTimeSeries<T> left,
        FixedSlotTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparse(left, right, policy, new MultiplyOperator<T>());
    }

    public static IReadOnlySparseTimeSeries<T> Multiply<T>(
        FixedSlotTimeSeries<T> left,
        DynamicSlotTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparse(left, right, policy, new MultiplyOperator<T>());
    }

    public static IReadOnlySparseTimeSeries<T> Multiply<T>(
        DynamicSlotTimeSeries<T> left,
        FixedSlotTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparse(left, right, policy, new MultiplyOperator<T>());
    }

    public static IReadOnlySparseTimeSeries<T> Multiply<T>(
        SortedArrayTimeSeries<T> left,
        DynamicSlotTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparse(left, right, policy, new MultiplyOperator<T>());
    }

    public static IReadOnlySparseTimeSeries<T> Multiply<T>(
        DynamicSlotTimeSeries<T> left,
        SortedArrayTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparse(left, right, policy, new MultiplyOperator<T>());
    }

    public static FixedSlotTimeSeries<T> Divide<T>(
        FixedSlotTimeSeries<T> left,
        FixedSlotTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return new(left.Period, left.CombineSlots(right, policy, new DivideOperator<T>()));
    }

    public static IReadOnlySparseTimeSeries<T> Divide<T>(
        FixedSlotTimeSeries<T> left,
        SortedArrayTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparse(left, right, policy, new DivideOperator<T>());
    }

    public static IReadOnlySparseTimeSeries<T> Divide<T>(
        SortedArrayTimeSeries<T> left,
        FixedSlotTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparse(left, right, policy, new DivideOperator<T>());
    }

    public static IReadOnlySparseTimeSeries<T> Divide<T>(
        FixedSlotTimeSeries<T> left,
        DynamicSlotTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparse(left, right, policy, new DivideOperator<T>());
    }

    public static IReadOnlySparseTimeSeries<T> Divide<T>(
        DynamicSlotTimeSeries<T> left,
        FixedSlotTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparse(left, right, policy, new DivideOperator<T>());
    }

    public static IReadOnlySparseTimeSeries<T> Divide<T>(
        SortedArrayTimeSeries<T> left,
        DynamicSlotTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparse(left, right, policy, new DivideOperator<T>());
    }

    public static IReadOnlySparseTimeSeries<T> Divide<T>(
        DynamicSlotTimeSeries<T> left,
        SortedArrayTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparse(left, right, policy, new DivideOperator<T>());
    }

    public static FixedSlotTimeSeries<T> Multiply<T>(FixedSlotTimeSeries<T> input, T scalar)
        where T : struct, INumber<T>
        => TransformExactScalar(input, scalar, new MultiplyOperator<T>());

    public static FixedSlotTimeSeries<T> Add<T>(FixedSlotTimeSeries<T> input, T scalar)
        where T : struct, INumber<T>
        => TransformExactScalar(input, scalar, new AddOperator<T>());

    public static FixedSlotTimeSeries<T> Divide<T>(FixedSlotTimeSeries<T> input, T scalar)
        where T : struct, INumber<T>
        => TransformExactScalar(input, scalar, new DivideOperator<T>());

    public static DynamicSlotTimeSeries<T> Add<T>(
        DynamicSlotTimeSeries<T> left,
        DynamicSlotTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return new(left.Period, AlignMode.Strict, left.CombineSlots(right, policy, new AddOperator<T>()));
    }

    public static DynamicSlotTimeSeries<T> Subtract<T>(
        DynamicSlotTimeSeries<T> left,
        DynamicSlotTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return new(left.Period, AlignMode.Strict, left.CombineSlots(right, policy, new SubtractOperator<T>()));
    }

    public static DynamicSlotTimeSeries<T> Multiply<T>(
        DynamicSlotTimeSeries<T> left,
        DynamicSlotTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return new(left.Period, AlignMode.Strict, left.CombineSlots(right, policy, new MultiplyOperator<T>()));
    }

    public static DynamicSlotTimeSeries<T> Divide<T>(
        DynamicSlotTimeSeries<T> left,
        DynamicSlotTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return new(left.Period, AlignMode.Strict, left.CombineSlots(right, policy, new DivideOperator<T>()));
    }

    public static DynamicSlotTimeSeries<T> Multiply<T>(DynamicSlotTimeSeries<T> input, T scalar)
        where T : struct, INumber<T>
        => TransformExactScalar(input, scalar, new MultiplyOperator<T>());

    public static DynamicSlotTimeSeries<T> Add<T>(DynamicSlotTimeSeries<T> input, T scalar)
        where T : struct, INumber<T>
        => TransformExactScalar(input, scalar, new AddOperator<T>());

    public static DynamicSlotTimeSeries<T> Divide<T>(DynamicSlotTimeSeries<T> input, T scalar)
        where T : struct, INumber<T>
        => TransformExactScalar(input, scalar, new DivideOperator<T>());

    public static SortedArrayTimeSeries<T> Add<T>(
        SortedArrayTimeSeries<T> left,
        SortedArrayTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
        => Add(left, right, policy, null);

    internal static SortedArrayTimeSeries<T> Add<T>(
        SortedArrayTimeSeries<T> left, SortedArrayTimeSeries<T> right,
        MissingValuePolicy policy, SortedArrayTimeSeries<T>? destination)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparse(left, right, policy, new AddOperator<T>(), destination);
    }

    public static SortedArrayTimeSeries<T> Subtract<T>(
        SortedArrayTimeSeries<T> left,
        SortedArrayTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
        => Subtract(left, right, policy, null);

    internal static SortedArrayTimeSeries<T> Subtract<T>(
        SortedArrayTimeSeries<T> left, SortedArrayTimeSeries<T> right,
        MissingValuePolicy policy, SortedArrayTimeSeries<T>? destination)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparse(left, right, policy, new SubtractOperator<T>(), destination);
    }

    public static SortedArrayTimeSeries<T> Multiply<T>(
        SortedArrayTimeSeries<T> left,
        SortedArrayTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
        => Multiply(left, right, policy, null);

    internal static SortedArrayTimeSeries<T> Multiply<T>(
        SortedArrayTimeSeries<T> left, SortedArrayTimeSeries<T> right,
        MissingValuePolicy policy, SortedArrayTimeSeries<T>? destination)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparse(left, right, policy, new MultiplyOperator<T>(), destination);
    }

    public static SortedArrayTimeSeries<T> Divide<T>(
        SortedArrayTimeSeries<T> left,
        SortedArrayTimeSeries<T> right,
        MissingValuePolicy policy = MissingValuePolicy.Intersection)
        where T : struct, INumber<T>
        => Divide(left, right, policy, null);

    internal static SortedArrayTimeSeries<T> Divide<T>(
        SortedArrayTimeSeries<T> left, SortedArrayTimeSeries<T> right,
        MissingValuePolicy policy, SortedArrayTimeSeries<T>? destination)
        where T : struct, INumber<T>
    {
        EnsureCompatible(left, right);
        return MergeSparse(left, right, policy, new DivideOperator<T>(), destination);
    }

    public static SortedArrayTimeSeries<T> Multiply<T>(SortedArrayTimeSeries<T> source, T scalar)
        where T : struct, INumber<T>
        => Multiply(source, scalar, null);

    internal static SortedArrayTimeSeries<T> Multiply<T>(
        SortedArrayTimeSeries<T> source, T scalar, SortedArrayTimeSeries<T>? destination)
        where T : struct, INumber<T>
        => TransformExactScalar(source, scalar, new MultiplyOperator<T>(), destination);

    public static SortedArrayTimeSeries<T> Add<T>(SortedArrayTimeSeries<T> source, T scalar)
        where T : struct, INumber<T>
        => Add(source, scalar, null);

    internal static SortedArrayTimeSeries<T> Add<T>(
        SortedArrayTimeSeries<T> source, T scalar, SortedArrayTimeSeries<T>? destination)
        where T : struct, INumber<T>
        => TransformExactScalar(source, scalar, new AddOperator<T>(), destination);

    public static SortedArrayTimeSeries<T> Divide<T>(SortedArrayTimeSeries<T> source, T scalar)
        where T : struct, INumber<T>
        => Divide(source, scalar, null);

    internal static SortedArrayTimeSeries<T> Divide<T>(
        SortedArrayTimeSeries<T> source, T scalar, SortedArrayTimeSeries<T>? destination)
        where T : struct, INumber<T>
        => TransformExactScalar(source, scalar, new DivideOperator<T>(), destination);

    private static FixedSlotTimeSeries<T> TransformExactScalar<T, TOp>(
        FixedSlotTimeSeries<T> source, T scalar, TOp op)
        where T : struct, INumber<T>
        where TOp : struct, INumericOperator<T>
    {
        TimeSeriesOperationPolicy.EnsureExactConcreteAdapter(source, source.Period, TimeSeriesResultAdapter.FixedSlot);
        return source.Transform(scalar, op);
    }

    private static DynamicSlotTimeSeries<T> TransformExactScalar<T, TOp>(
        DynamicSlotTimeSeries<T> source, T scalar, TOp op)
        where T : struct, INumber<T>
        where TOp : struct, INumericOperator<T>
    {
        TimeSeriesOperationPolicy.EnsureExactConcreteAdapter(source, source.Period, TimeSeriesResultAdapter.DynamicSlot);
        return source.Transform(scalar, op);
    }

    private static SortedArrayTimeSeries<T> TransformExactScalar<T, TOp>(
        SortedArrayTimeSeries<T> source, T scalar, TOp op, SortedArrayTimeSeries<T>? destination = null)
        where T : struct, INumber<T>
        where TOp : struct, INumericOperator<T>
    {
        TimeSeriesOperationPolicy.EnsureExactConcreteAdapter(source, source.Period, TimeSeriesResultAdapter.SortedArray);
        var values = source.Values;
        destination ??= new SortedArrayTimeSeries<T>(source.Period, values.Length);
        destination.PrepareOutput(source, null, values.Length, out var keys, out var output);
        source.TickKeys.CopyTo(keys);
        NumericSpanOperations<T>.Transform(values, scalar, output, op);
        destination.SetCount(values.Length);
        return destination;
    }

    private static SortedArrayTimeSeries<T> MergeSparse<T, TOp>(
        IReadOnlySparseTimeSeries<T> left,
        IReadOnlySparseTimeSeries<T> right,
        MissingValuePolicy policy,
        TOp op)
        where T : struct, INumber<T>
        where TOp : struct, INumericOperator<T>
    {
        var aligned = (left, right) switch
        {
            (SortedArrayTimeSeries<T> a, SortedArrayTimeSeries<T> b) => MergeSparse(a, b, policy, op),
            (FixedSlotTimeSeries<T> a, FixedSlotTimeSeries<T> b) => a.CombineAlignedAsSorted(b, op),
            (DynamicSlotTimeSeries<T> a, DynamicSlotTimeSeries<T> b) => a.CombineAlignedAsSorted(b, op),
            _ => null
        };
        if (aligned != null)
            return aligned;

        var capacity = policy == MissingValuePolicy.UnionWithZero
            ? left.ExplicitPointCount + right.ExplicitPointCount
            : Math.Min(left.ExplicitPointCount, right.ExplicitPointCount);
        var keys = new long[capacity];
        var values = new T[capacity];
        var count = 0;

        // A slot lookup is constant time. Probe from the smaller window or from sorted keys.
        var leftSlots = left is FixedSlotTimeSeries<T> or DynamicSlotTimeSeries<T>;
        var rightSlots = right is FixedSlotTimeSeries<T> or DynamicSlotTimeSeries<T>;
        if (policy == MissingValuePolicy.Intersection && (leftSlots || rightSlots))
        {
            var probeLeft = leftSlots && (!rightSlots || left.ExplicitPointCount >= right.ExplicitPointCount);
            var probe = probeLeft ? left : right;
            var source = probeLeft ? right : left;
            foreach (var point in source.GetPoints())
            {
                if (!probe.TryGetValue(point.Timestamp, out var other))
                    continue;

                keys[count] = point.Timestamp.UtcTicks;
                values[count++] = probeLeft ? op.Apply(other, point.Value) : op.Apply(point.Value, other);
            }
            return new(left.Period, keys, values, count);
        }

        using var l = left.GetPoints().GetEnumerator();
        using var r = right.GetPoints().GetEnumerator();
        var hasLeft = l.MoveNext();
        var hasRight = r.MoveNext();
        while (hasLeft || hasRight)
        {
            if (policy == MissingValuePolicy.Intersection && !(hasLeft && hasRight))
                break;
            var compare = !hasLeft ? 1 : !hasRight ? -1 : l.Current.Timestamp.CompareTo(r.Current.Timestamp);
            if (compare != 0 && policy == MissingValuePolicy.Throw)
                throw new InvalidOperationException($"Missing value at {(compare < 0 ? l.Current : r.Current).Timestamp:O}.");

            if (compare == 0 || policy == MissingValuePolicy.UnionWithZero)
            {
                keys[count] = (compare <= 0 ? l.Current : r.Current).Timestamp.UtcTicks;
                values[count++] = op.Apply(compare <= 0 ? l.Current.Value : T.Zero, compare >= 0 ? r.Current.Value : T.Zero);
            }
            if (compare <= 0)
                hasLeft = l.MoveNext();
            if (compare >= 0)
                hasRight = r.MoveNext();
        }

        return new(left.Period, keys, values, count);
    }

    private static SortedArrayTimeSeries<T> MergeSparse<T, TOp>(
        SortedArrayTimeSeries<T> left,
        SortedArrayTimeSeries<T> right,
        MissingValuePolicy policy,
        TOp op,
        SortedArrayTimeSeries<T>? destination = null)
        where T : struct, INumber<T>
        where TOp : struct, INumericOperator<T>
    {
        var lk = left.TickKeys;
        var lv = left.Values;
        var rk = right.TickKeys;
        var rv = right.Values;

        bool aligned = lk.SequenceEqual(rk);
        int capacity = aligned ? lk.Length : policy == MissingValuePolicy.Intersection
            ? Math.Min(lk.Length, rk.Length)
            : lk.Length + rk.Length;
        bool reuse = destination != null;
        destination ??= new SortedArrayTimeSeries<T>(left.Period, capacity);
        destination.PrepareOutput(left, right, capacity, out var outK, out var outV);
        if (aligned)
        {
            lk.CopyTo(outK);
            NumericSpanOperations<T>.Combine(lv, rv, outV, op);
            destination.SetCount(lk.Length);
            return destination;
        }

        var n = 0;
        var li = 0;
        var ri = 0;

        while (li < lk.Length && ri < rk.Length)
        {
            var lt = lk[li];
            var rt = rk[ri];
            if (lt == rt)
            {
                outK[n] = lt;
                outV[n] = op.Apply(lv[li], rv[ri]);
                n++;
                li++;
                ri++;
                continue;
            }

            if (lt < rt)
            {
                if (policy == MissingValuePolicy.UnionWithZero)
                {
                    outK[n] = lt;
                    outV[n] = op.Apply(lv[li], T.Zero);
                    n++;
                }
                else if (policy == MissingValuePolicy.Throw)
                {
                    throw new InvalidOperationException($"Tick {lt} exists in left but not right.");
                }

                li++;
                continue;
            }

            if (policy == MissingValuePolicy.UnionWithZero)
            {
                outK[n] = rt;
                outV[n] = op.Apply(T.Zero, rv[ri]);
                n++;
            }
            else if (policy == MissingValuePolicy.Throw)
            {
                throw new InvalidOperationException($"Tick {rt} exists in right but not left.");
            }

            ri++;
        }

        if (policy == MissingValuePolicy.Throw && (li < lk.Length || ri < rk.Length))
            throw new InvalidOperationException("The series have different trailing timestamps.");

        if (policy == MissingValuePolicy.UnionWithZero)
        {
            while (li < lk.Length)
            {
                outK[n] = lk[li];
                outV[n] = op.Apply(lv[li], T.Zero);
                n++;
                li++;
            }

            while (ri < rk.Length)
            {
                outK[n] = rk[ri];
                outV[n] = op.Apply(T.Zero, rv[ri]);
                n++;
                ri++;
            }
        }

        destination.SetCount(n, trim: !reuse);
        return destination;
    }

    private static IReadOnlySparseTimeSeries<T> TransformSparseCompatibility<T, TOp>(
        IReadOnlySparseTimeSeries<T> source, TOp op, T operand)
        where T : struct, INumber<T>
        where TOp : struct, INumericOperator<T>
    {
        if (source is SortedArrayTimeSeries<T> sorted)
            return TransformExactScalar(sorted, operand, op);

        EnsureCompatibilityAdapter(source, TimeSeriesResultAdapter.SortedArray);
        var keys = new long[source.ExplicitPointCount];
        var values = new T[keys.Length];
        var count = 0;
        foreach (var point in source.GetPoints())
        {
            keys[count] = point.Timestamp.UtcTicks;
            values[count++] = op.Apply(point.Value, operand);
        }
        return new SortedArrayTimeSeries<T>(source.Period, keys, values, count);
    }

    private static SortedArrayTimeSeries<T> MergeSparseWithBoundedStepwise<T, TOp>(
        IReadOnlySparseTimeSeries<T> sparse,
        IBoundedStepwiseTimeSeries<T> stepwise,
        MissingValuePolicy policy,
        TOp op,
        bool stepwiseFirst = false)
        where T : struct, INumber<T>
        where TOp : struct, INumericOperator<T>
    {
        var keys = new long[sparse.ExplicitPointCount];
        var values = new T[keys.Length];
        var count = 0;
        var index = 0;
        var start = stepwise.LogicalRangeStart;
        var end = stepwise.LogicalRangeEnd;
        var ordered = sparse is FixedSlotTimeSeries<T> or DynamicSlotTimeSeries<T> or SortedArrayTimeSeries<T>;
        foreach (var point in sparse.GetPoints())
        {
            var value = T.Zero;
            if (point.Timestamp < start || point.Timestamp > end)
            {
                if (policy == MissingValuePolicy.Intersection)
                    continue;
                if (policy == MissingValuePolicy.Throw)
                    throw new InvalidOperationException(
                        $"Timestamp {point.Timestamp:O} exists in sparse input but not bounded stepwise logical range.");
            }
            else if (ordered && stepwise is StepwiseTimeSeries<T> steps)
            {
                value = steps.ReadRun(PeriodGeometry.ToSlot(point.Timestamp, sparse.Period), ref index, out _);
            }
            else
            {
                stepwise.TryGetValue(point.Timestamp, out value);
            }

            keys[count] = point.Timestamp.UtcTicks;
            values[count++] = stepwiseFirst ? op.Apply(value, point.Value) : op.Apply(point.Value, value);
        }
        return new(sparse.Period, keys, values, count);
    }

    private static StepwiseTimeSeries<T> MergeStepwise<T, TOp>(
        IBoundedStepwiseTimeSeries<T> left,
        IBoundedStepwiseTimeSeries<T> right,
        MissingValuePolicy policy,
        TOp op)
        where T : struct, INumber<T>
        where TOp : struct, INumericOperator<T>
    {
        var leftStart = PeriodGeometry.ToSlot(left.LogicalRangeStart, left.Period);
        var leftEnd = PeriodGeometry.ToSlot(left.LogicalRangeEnd, left.Period);
        var rightStart = PeriodGeometry.ToSlot(right.LogicalRangeStart, right.Period);
        var rightEnd = PeriodGeometry.ToSlot(right.LogicalRangeEnd, right.Period);

        long resultStart;
        long resultEnd;

        switch (policy)
        {
            case MissingValuePolicy.Intersection:
                resultStart = Math.Max(leftStart, rightStart);
                resultEnd = Math.Min(leftEnd, rightEnd);
                if (resultEnd < resultStart)
                    throw new InvalidOperationException("Bounded stepwise intersection requires an overlapping logical range.");
                break;
            case MissingValuePolicy.Throw:
                if (leftStart != rightStart || leftEnd != rightEnd)
                    throw new InvalidOperationException("Bounded stepwise throw semantics require identical logical ranges.");

                resultStart = leftStart;
                resultEnd = leftEnd;
                break;
            case MissingValuePolicy.UnionWithZero:
                resultStart = Math.Min(leftStart, rightStart);
                resultEnd = Math.Max(leftEnd, rightEnd);
                if (Math.Max(leftStart, rightStart) - Math.Min(leftEnd, rightEnd) > 1)
                {
                    throw new InvalidOperationException(
                        "Bounded stepwise union-with-zero requires overlapping or contiguous logical ranges.");
                }

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(policy), policy, null);
        }

        var li = 0;
        var ri = 0;
        var a = ReadRun(left, resultStart, ref li, out var nextLeft);
        var b = ReadRun(right, resultStart, ref ri, out var nextRight);
        var result = new StepwiseTimeSeries<T>(left.Period, PeriodGeometry.FromSlot(resultStart, left.Period),
            PeriodGeometry.FromSlot(resultEnd, left.Period), op.Apply(a, b));
        while (Math.Min(nextLeft, nextRight) <= resultEnd)
        {
            var slot = Math.Min(nextLeft, nextRight);
            if (slot == nextLeft)
                a = ReadRun(left, slot, ref li, out nextLeft);
            if (slot == nextRight)
                b = ReadRun(right, slot, ref ri, out nextRight);
            result.AppendRun(slot, op.Apply(a, b));
        }
        return result;
    }

    private static T ReadRun<T>(IBoundedStepwiseTimeSeries<T> source, long slot, ref int index, out long next)
        where T : struct, INumber<T>
    {
        if (source is StepwiseTimeSeries<T> steps)
            return steps.ReadRun(slot, ref index, out next);

        next = slot + 1;
        return source.TryGetValue(PeriodGeometry.FromSlot(slot, source.Period), out var value) ? value : T.Zero;
    }

    private static StepwiseTimeSeries<T> TransformStepwise<T, TOp>(
        IBoundedStepwiseTimeSeries<T> source,
        TOp op,
        T operand)
        where T : struct, INumber<T>
        where TOp : struct, INumericOperator<T>
    {
        var start = PeriodGeometry.ToSlot(source.LogicalRangeStart, source.Period);
        var end = PeriodGeometry.ToSlot(source.LogicalRangeEnd, source.Period);
        var index = 0;
        var initial = op.Apply(ReadRun(source, start, ref index, out var next), operand);
        var result = new StepwiseTimeSeries<T>(source.Period, source.LogicalRangeStart, source.LogicalRangeEnd, initial);
        while (next <= end)
        {
            var slot = next;
            var value = ReadRun(source, slot, ref index, out next);
            result.AppendRun(slot, op.Apply(value, operand));
        }
        return result;
    }

    private static bool TryBinaryAsSparseTarget<T, TResult, TOp>(
        IReadOnlyTimeSeries<T> left,
        IReadOnlyTimeSeries<T> right,
        MissingValuePolicy policy,
        TimeSeriesResultTarget target,
        TOp op,
        out TResult? result)
        where T : struct, INumber<T>
        where TOp : struct, INumericOperator<T>
        where TResult : class, IReadOnlyTimeSeries<T>
    {
        var decision = TimeSeriesOperationPolicy.DecideSpecialization(left, right, target);
        if (!decision.IsValid)
        {
            result = null;
            return false;
        }

        var window = (left, right) switch
        {
            (FixedSlotTimeSeries<T> a, FixedSlotTimeSeries<T> b) => a.CombineSlots(b, policy, op),
            (DynamicSlotTimeSeries<T> a, DynamicSlotTimeSeries<T> b) => a.CombineSlots(b, policy, op),
            _ => null
        };
        if (window != null)
        {
            IReadOnlyTimeSeries<T> series = decision.Adapter == TimeSeriesResultAdapter.FixedSlot
                ? new FixedSlotTimeSeries<T>(left.Period, window)
                : new DynamicSlotTimeSeries<T>(left.Period, AlignMode.Strict, window);
            result = (TResult)series;
        }
        else
        {
            result = (TResult)TimeSeriesOperationPolicy.AdaptSparse(
                ExecuteSparseBinaryOperation(left, right, policy, op), decision);
        }
        return true;
    }

    private static bool TryBinaryAsBoundedStepwiseTarget<T, TOp>(
        IReadOnlyTimeSeries<T> left,
        IReadOnlyTimeSeries<T> right,
        MissingValuePolicy policy,
        TOp op,
        out StepwiseTimeSeries<T>? result)
        where T : struct, INumber<T>
        where TOp : struct, INumericOperator<T>
    {
        var decision = TimeSeriesOperationPolicy.DecideSpecialization(left, right, TimeSeriesResultTarget.BoundedStepwise);
        if (!decision.IsValid)
        {
            result = null;
            return false;
        }

        result = ExecuteBoundedStepwiseBinaryOperation(left, right, policy, op);
        return true;
    }

    private static SortedArrayTimeSeries<T> ExecuteSparseBinaryOperation<T, TOp>(
        IReadOnlyTimeSeries<T> left,
        IReadOnlyTimeSeries<T> right,
        MissingValuePolicy policy,
        TOp op)
        where T : struct, INumber<T>
        where TOp : struct, INumericOperator<T>
        => (left, right) switch
        {
            (IReadOnlySparseTimeSeries<T> sparseLeft, IReadOnlySparseTimeSeries<T> sparseRight) =>
                MergeSparse(sparseLeft, sparseRight, policy, op),
            (IReadOnlySparseTimeSeries<T> sparseLeft, IBoundedStepwiseTimeSeries<T> stepwiseRight) =>
                MergeSparseWithBoundedStepwise(sparseLeft, stepwiseRight, policy, op),
            (IBoundedStepwiseTimeSeries<T> stepwiseLeft, IReadOnlySparseTimeSeries<T> sparseRight) =>
                MergeSparseWithBoundedStepwise(sparseRight, stepwiseLeft, policy, op, stepwiseFirst: true),
            _ => throw new InvalidOperationException("Sparse specialization requires sparse arithmetic semantics.")
        };

    private static StepwiseTimeSeries<T> ExecuteBoundedStepwiseBinaryOperation<T, TOp>(
        IReadOnlyTimeSeries<T> left,
        IReadOnlyTimeSeries<T> right,
        MissingValuePolicy policy,
        TOp op)
        where T : struct, INumber<T>
        where TOp : struct, INumericOperator<T>
    {
        if (left is not IBoundedStepwiseTimeSeries<T> stepwiseLeft || right is not IBoundedStepwiseTimeSeries<T> stepwiseRight)
            throw new InvalidOperationException("Bounded stepwise specialization requires bounded stepwise arithmetic semantics.");

        return MergeStepwise(stepwiseLeft, stepwiseRight, policy, op);
    }

    private static void EnsureCompatible<T>(IReadOnlyTimeSeries<T> left, IReadOnlyTimeSeries<T> right)
        where T : struct, INumber<T>
    {
        var decision = TimeSeriesOperationPolicy.DecideCompatibility(left, right);
        var expectedAdapter = decision.SemanticFamily == TimeSeriesSemanticFamily.BoundedStepwise
            ? TimeSeriesResultAdapter.BoundedStepwise
            : TimeSeriesResultAdapter.SortedArray;

        if (decision.Adapter != expectedAdapter)
            throw new NotSupportedException("The selected compatibility result cannot represent this operation.");
    }

    private static void EnsureCompatibilityAdapter<T>(
        IReadOnlyTimeSeries<T> source,
        TimeSeriesResultAdapter expectedAdapter)
        where T : struct, INumber<T>
    {
        var decision = TimeSeriesOperationPolicy.DecideCompatibility(source, source.Period);
        if (decision.Adapter != expectedAdapter)
            throw new NotSupportedException("The selected compatibility result cannot represent this operation.");
    }

    private static void EnsureCompatible<T>(FixedSlotTimeSeries<T> left, FixedSlotTimeSeries<T> right)
        where T : struct, INumber<T>
        => TimeSeriesOperationPolicy.EnsureExactConcreteAdapter(left, right, TimeSeriesResultAdapter.FixedSlot);

    private static void EnsureCompatible<T>(DynamicSlotTimeSeries<T> left, DynamicSlotTimeSeries<T> right)
        where T : struct, INumber<T>
        => TimeSeriesOperationPolicy.EnsureExactConcreteAdapter(left, right, TimeSeriesResultAdapter.DynamicSlot);

    private static void EnsureCompatible<T>(SortedArrayTimeSeries<T> left, SortedArrayTimeSeries<T> right)
        where T : struct, INumber<T>
        => TimeSeriesOperationPolicy.EnsureExactConcreteAdapter(left, right, TimeSeriesResultAdapter.SortedArray);
}
