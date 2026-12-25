using System.Numerics;

namespace Chrono.TimeSeries;

// Irregular math also powers the formula evaluator's reusable timestamp buffers.
internal static class SortedArrayMath
{
    internal static SortedArrayStorage<T> Add<T>(SortedArrayStorage<T> left, SortedArrayStorage<T> right,
        MissingValuePolicy policy, SortedArrayStorage<T>? output) where T : struct, INumber<T>
        => Combine(left, right, policy, new AddOperator<T>(), output);

    internal static SortedArrayStorage<T> Add<T>(SortedArrayStorage<T> source, T scalar,
        SortedArrayStorage<T>? output) where T : struct, INumber<T>
        => Transform(source, scalar, new AddOperator<T>(), output);

    internal static SortedArrayStorage<T> Subtract<T>(SortedArrayStorage<T> left, SortedArrayStorage<T> right,
        MissingValuePolicy policy, SortedArrayStorage<T>? output) where T : struct, INumber<T>
        => Combine(left, right, policy, new SubtractOperator<T>(), output);

    internal static SortedArrayStorage<T> Multiply<T>(SortedArrayStorage<T> left, SortedArrayStorage<T> right,
        MissingValuePolicy policy, SortedArrayStorage<T>? output) where T : struct, INumber<T>
        => Combine(left, right, policy, new MultiplyOperator<T>(), output);

    internal static SortedArrayStorage<T> Multiply<T>(SortedArrayStorage<T> source, T scalar,
        SortedArrayStorage<T>? output) where T : struct, INumber<T>
        => Transform(source, scalar, new MultiplyOperator<T>(), output);

    internal static SortedArrayStorage<T> Divide<T>(SortedArrayStorage<T> left, SortedArrayStorage<T> right,
        MissingValuePolicy policy, SortedArrayStorage<T>? output) where T : struct, INumber<T>
        => Combine(left, right, policy, new DivideOperator<T>(), output);

    internal static SortedArrayStorage<T> Divide<T>(SortedArrayStorage<T> source, T scalar,
        SortedArrayStorage<T>? output) where T : struct, INumber<T>
        => Transform(source, scalar, new DivideOperator<T>(), output);

    internal static SortedArrayStorage<T> Transform<T, TOp>(SortedArrayStorage<T> source, T scalar, TOp op,
        SortedArrayStorage<T>? destination = null)
        where T : struct, INumber<T>
        where TOp : struct, INumericOperator<T>
    {
        var values = source.Values;
        destination ??= new SortedArrayStorage<T>(values.Length);
        destination.PrepareOutput(source, null, values.Length, out var keys, out var output);
        source.TickKeys.CopyTo(keys);
        NumericSpanOperations<T>.Transform(values, scalar, output, op);
        destination.SetCount(values.Length);
        return destination;
    }

    internal static SortedArrayStorage<T> Combine<T, TOp>(
        SortedArrayStorage<T> left,
        SortedArrayStorage<T> right,
        MissingValuePolicy policy,
        TOp op,
        SortedArrayStorage<T>? destination = null)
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
        destination ??= new SortedArrayStorage<T>(capacity);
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
}
