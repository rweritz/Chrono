using System.Numerics;

namespace Chrono.TimeSeries;

internal sealed partial class AdaptiveWindow<T>
{
    public AdaptiveWindow<T> Transform<TOp>(T scalar, TOp op)
        where TOp : struct, INumericOperator<T>
    {
        var result = new AdaptiveWindow<T>();
        result._pages.EnsureCapacity(_pages.Count);
        foreach (var key in OrderedKeys)
        {
            var page = _pages[key];
            var output = new AdaptiveBlock<T>[page.Length];
            for (int i = 0; i < page.Length; i++)
                if (page[i].Present != 0)
                    output[i] = page[i].Transform(scalar, op);
            result._pages.Add(key, output);
        }
        result._highBlock = _highBlock;
        result.Count = Count;
        return result;
    }

    // Merge by absolute block number. Even a union across centuries only visits
    // populated pages. A dense operand supplies one temporary block at a time.
    public static AdaptiveWindow<T> Combine<TOp>(
        IEnumerable<(long Number, AdaptiveBlock<T> Block)> left,
        IEnumerable<(long Number, AdaptiveBlock<T> Block)> right,
        MissingValuePolicy policy, TOp op)
        where TOp : struct, INumericOperator<T>
    {
        var result = new AdaptiveWindow<T>();
        using var a = left.GetEnumerator();
        using var b = right.GetEnumerator();
        var hasLeft = a.MoveNext();
        var hasRight = b.MoveNext();
        while (hasLeft || hasRight)
        {
            if (policy == MissingValuePolicy.Intersection && !(hasLeft && hasRight))
                break;

            var x = hasLeft ? a.Current.Number : long.MaxValue;
            var y = hasRight ? b.Current.Number : long.MaxValue;
            var number = Math.Min(x, y);
            var l = x == number ? a.Current.Block : default;
            var r = y == number ? b.Current.Block : default;
            var mask = policy == MissingValuePolicy.Intersection ? l.Present & r.Present : l.Present | r.Present;
            if (mask != 0)
            {
                result.WritableBlock(number, compactPrevious: false) = CombineBlock(number, l, r, mask, policy, op);
                result.Count += BitOperations.PopCount(mask);
            }

            if (x == number) hasLeft = a.MoveNext();
            if (y == number) hasRight = b.MoveNext();
        }
        return result;
    }

    private static AdaptiveBlock<T> CombineBlock<TOp>(long number, AdaptiveBlock<T> left,
        AdaptiveBlock<T> right, ulong mask, MissingValuePolicy policy, TOp op)
        where TOp : struct, INumericOperator<T>
    {
        if (left.Encoding == BlockEncoding.Constant && right.Encoding == BlockEncoding.Constant &&
            (policy == MissingValuePolicy.Intersection || left.Present == right.Present))
        {
            var constant = new AdaptiveBlock<T>();
            constant.Fill(mask, op.Apply(left.Constant, right.Constant));
            return constant;
        }

        if (left.TryCombinePacked(right, op, out var packed))
            return packed;

        var values = new T[64];
        if (left.Present == ulong.MaxValue && right.Present == ulong.MaxValue &&
            left.Encoding == BlockEncoding.Dense && right.Encoding == BlockEncoding.Dense)
        {
            NumericSpanOperations<T>.Combine(left.Values, right.Values, values, op);
        }
        else
        {
            for (var bits = mask; bits != 0; bits &= bits - 1)
            {
                var index = BitOperations.TrailingZeroCount(bits);
                var bit = 1UL << index;
                if (policy == MissingValuePolicy.Throw && ((left.Present ^ right.Present) & bit) != 0)
                    throw new InvalidOperationException($"Missing value at slot {(number << 6) + index}.");

                var a = (left.Present & bit) != 0 ? left.Read(index) : T.Zero;
                var b = (right.Present & bit) != 0 ? right.Read(index) : T.Zero;
                values[index] = op.Apply(a, b);
            }
        }

        var output = AdaptiveBlock<T>.FromDense(mask, values);
        output.Optimize();
        return output;
    }

    public AdaptiveWindow<TOut> Aggregate<TOut, TAggregator>(Granularity source, Granularity target, TAggregator aggregator)
        where TOut : struct, INumber<TOut>
        where TAggregator : struct, IAggregator<T, TOut>
    {
        var result = new AdaptiveWindow<TOut>();
        var grouped = PeriodGeometry.TryGetSlotGrouping(source, target, out int factor, out long origin);
        var targetGrid = new PeriodGeometry.SlotGrid(target, AlignMode.Truncate);
        long bucket = 0;
        int count = 0;

        foreach (var (number, block) in GetBlocks())
        {
            var start = number << 6;
            var mask = block.Present;
            while (mask != 0)
            {
                var slot = start + BitOperations.TrailingZeroCount(mask);
                long next;
                ulong fragment;
                if (grouped)
                {
                    next = Math.DivRem(slot - origin, factor, out var remainder);
                    if (remainder < 0)
                        next--;
                    var end = Math.Min(64, origin + (next + 1) * factor - start);
                    fragment = mask & (ulong.MaxValue >> (64 - (int)end));
                }
                else
                {
                    // Irregular bucket boundaries require timestamp conversion.
                    next = targetGrid.ToSlot(PeriodGeometry.FromSlot(slot, source));
                    fragment = 1UL << (int)(slot & 63);
                }

                if (count == 0 || next != bucket)
                {
                    if (count != 0)
                        result.Set(bucket, Complete(ref aggregator, count));
                    bucket = next;
                    count = 0;
                    aggregator.Reset();
                }

                mask &= ~fragment;
                count += BitOperations.PopCount(fragment);
                if (typeof(TAggregator) == typeof(CountAggregator<T>))
                    continue;

                // Sum, average and custom aggregators retain the exact input order.
                if (block.Encoding == BlockEncoding.Constant && aggregator is IIdempotentAggregator)
                    aggregator.Add(block.Constant);
                else
                    for (; fragment != 0; fragment &= fragment - 1)
                        aggregator.Add(block.Read(BitOperations.TrailingZeroCount(fragment)));
            }
        }

        if (count != 0)
            result.Set(bucket, Complete(ref aggregator, count));
        result.Optimize();
        return result;

        static TOut Complete(ref TAggregator state, int count) =>
            typeof(TAggregator) == typeof(CountAggregator<T>) ? TOut.CreateChecked(count) : state.Complete(count);
    }
}
