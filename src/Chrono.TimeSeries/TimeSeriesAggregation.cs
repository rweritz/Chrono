using System.Numerics;

namespace Chrono.TimeSeries;

public static class TimeSeriesAggregation
{
    public static bool TryAggregateAsSlotTimeSeries<TIn, TOut, TAggregator>(
        IReadOnlyTimeSeries<TIn> source,
        Period targetPeriod,
        out SlotTimeSeries<TOut>? result,
        TAggregator aggregator = default)
        where TIn : struct, INumber<TIn>
        where TOut : struct, INumber<TOut>
        where TAggregator : struct, IAggregator<TIn, TOut>
    {
        if (!TimeSeriesOperationPolicy.DecideSpecialization(source, targetPeriod, TimeSeriesResultTarget.Slot).IsValid)
        {
            result = null;
            return false;
        }

        result = source is SlotTimeSeries<TIn> slots
            ? Aggregate<TIn, TOut, TAggregator>(slots, targetPeriod, aggregator)
            : TimeSeriesOperationPolicy.ToSlotTimeSeries(Aggregate<TIn, TOut, TAggregator>(
                (IReadOnlySparseTimeSeries<TIn>)source, targetPeriod, aggregator));
        return true;
    }

    public static bool TryAggregateAsBoundedStepwiseTimeSeries<TIn, TOut, TAggregator>(
        IReadOnlyTimeSeries<TIn> source,
        Period targetPeriod,
        out StepwiseTimeSeries<TOut>? result,
        TAggregator aggregator = default)
        where TIn : struct, INumber<TIn>
        where TOut : struct, INumber<TOut>
        where TAggregator : struct, IAggregator<TIn, TOut>
    {
        if (!TimeSeriesOperationPolicy.DecideSpecialization(source, targetPeriod, TimeSeriesResultTarget.BoundedStepwise).IsValid)
        {
            result = null;
            return false;
        }

        result = (StepwiseTimeSeries<TOut>)Aggregate<TIn, TOut, TAggregator>((IBoundedStepwiseTimeSeries<TIn>)source, targetPeriod, aggregator);
        return true;
    }

    public static bool TryResampleAsSlotTimeSeries<T>(
        IReadOnlyTimeSeries<T> source,
        Period targetPeriod,
        out SlotTimeSeries<T>? result)
        where T : struct, INumber<T>
        => TryAggregateAsSlotTimeSeries<T, T, IdentityAggregator<T>>(source, targetPeriod, out result);

    public static bool TryResampleAsBoundedStepwiseTimeSeries<T>(
        IReadOnlyTimeSeries<T> source,
        Period targetPeriod,
        out StepwiseTimeSeries<T>? result)
        where T : struct, INumber<T>
        => TryAggregateAsBoundedStepwiseTimeSeries<T, T, IdentityAggregator<T>>(source, targetPeriod, out result);

    public static IReadOnlySparseTimeSeries<TOut> Aggregate<TIn, TOut, TAggregator>(
        IReadOnlySparseTimeSeries<TIn> source,
        Period targetPeriod,
        TAggregator aggregator = default)
        where TIn : struct, INumber<TIn>
        where TOut : struct, INumber<TOut>
        where TAggregator : struct, IAggregator<TIn, TOut>
    {
        var decision = TimeSeriesOperationPolicy.DecideCompatibility(source, targetPeriod);
        if (source.ExplicitPointCount == 0)
            return TimeSeriesOperationPolicy.AdaptSparse(new SortedArrayTimeSeries<TOut>(targetPeriod), decision);

        var buckets = AggregateSparsePoints<TIn, TOut, TAggregator>(source.GetPoints(), targetPeriod, aggregator);
        var sparse = new SortedArrayTimeSeries<TOut>(targetPeriod, buckets.Keys, buckets.Values, buckets.Keys.Length);
        return TimeSeriesOperationPolicy.AdaptSparse(sparse, decision);
    }

    public static IReadOnlySparseTimeSeries<T> Sum<T>(IReadOnlySparseTimeSeries<T> source, Period targetPeriod)
        where T : struct, INumber<T>
        => Aggregate<T, T, SumAggregator<T>>(source, targetPeriod);

    public static IReadOnlySparseTimeSeries<T> Average<T>(IReadOnlySparseTimeSeries<T> source, Period targetPeriod)
        where T : struct, INumber<T>
        => Aggregate<T, T, AverageAggregator<T>>(source, targetPeriod);

    public static IReadOnlySparseTimeSeries<T> Min<T>(IReadOnlySparseTimeSeries<T> source, Period targetPeriod)
        where T : struct, INumber<T>, IMinMaxValue<T>
        => Aggregate<T, T, MinAggregator<T>>(source, targetPeriod);

    public static IReadOnlySparseTimeSeries<T> Max<T>(IReadOnlySparseTimeSeries<T> source, Period targetPeriod)
        where T : struct, INumber<T>, IMinMaxValue<T>
        => Aggregate<T, T, MaxAggregator<T>>(source, targetPeriod);

    public static IReadOnlySparseTimeSeries<int> Count<T>(IReadOnlySparseTimeSeries<T> source, Period targetPeriod)
        where T : struct, INumber<T>
        => Aggregate<T, int, CountAggregator<T>>(source, targetPeriod);

    public static IReadOnlySparseTimeSeries<T> Resample<T>(IReadOnlySparseTimeSeries<T> source, Period targetPeriod)
        where T : struct, INumber<T>
        => Aggregate<T, T, IdentityAggregator<T>>(source, targetPeriod);

    public static IBoundedStepwiseTimeSeries<TOut> Aggregate<TIn, TOut, TAggregator>(
        IBoundedStepwiseTimeSeries<TIn> source,
        Period targetPeriod,
        TAggregator aggregator = default)
        where TIn : struct, INumber<TIn>
        where TOut : struct, INumber<TOut>
        where TAggregator : struct, IAggregator<TIn, TOut>
    {
        var decision = TimeSeriesOperationPolicy.DecideCompatibility(source, targetPeriod);
        if (decision.Adapter != TimeSeriesResultAdapter.BoundedStepwise)
            throw new InvalidOperationException("Bounded stepwise aggregation requires a bounded stepwise result adapter.");

        return AggregateStepwise<TIn, TOut, TAggregator>(source, targetPeriod, aggregator);
    }

    public static IBoundedStepwiseTimeSeries<T> Sum<T>(IBoundedStepwiseTimeSeries<T> source, Period targetPeriod)
        where T : struct, INumber<T>
        => Aggregate<T, T, SumAggregator<T>>(source, targetPeriod);

    public static IBoundedStepwiseTimeSeries<T> Average<T>(IBoundedStepwiseTimeSeries<T> source, Period targetPeriod)
        where T : struct, INumber<T>
        => Aggregate<T, T, AverageAggregator<T>>(source, targetPeriod);

    public static IBoundedStepwiseTimeSeries<T> Min<T>(IBoundedStepwiseTimeSeries<T> source, Period targetPeriod)
        where T : struct, INumber<T>, IMinMaxValue<T>
        => Aggregate<T, T, MinAggregator<T>>(source, targetPeriod);

    public static IBoundedStepwiseTimeSeries<T> Max<T>(IBoundedStepwiseTimeSeries<T> source, Period targetPeriod)
        where T : struct, INumber<T>, IMinMaxValue<T>
        => Aggregate<T, T, MaxAggregator<T>>(source, targetPeriod);

    public static IBoundedStepwiseTimeSeries<int> Count<T>(IBoundedStepwiseTimeSeries<T> source, Period targetPeriod)
        where T : struct, INumber<T>
        => Aggregate<T, int, CountAggregator<T>>(source, targetPeriod);

    public static IBoundedStepwiseTimeSeries<T> Resample<T>(IBoundedStepwiseTimeSeries<T> source, Period targetPeriod)
        where T : struct, INumber<T>
        => Aggregate<T, T, IdentityAggregator<T>>(source, targetPeriod);

    public static SortedArrayTimeSeries<TOut> Aggregate<TIn, TOut, TAggregator>(
        SortedArrayTimeSeries<TIn> source,
        Period targetPeriod,
        TAggregator aggregator = default)
        where TIn : struct, INumber<TIn>
        where TOut : struct, INumber<TOut>
        where TAggregator : struct, IAggregator<TIn, TOut>
    {
        TimeSeriesOperationPolicy.EnsureExactConcreteAdapter(source, targetPeriod, TimeSeriesResultAdapter.SortedArray);
        if (source.ExplicitPointCount == 0)
            return new SortedArrayTimeSeries<TOut>(targetPeriod);

        var keys = source.TickKeys;
        var values = source.Values;

        var outKeys = new long[keys.Length];
        var outValues = new TOut[keys.Length];
        var outCount = 0;

        var fixedStep = PeriodGeometry.TryGetFixedTicks(targetPeriod, out var ticksPerBucket);
        long BucketStart(long key) => fixedStep
            ? PeriodGeometry.FloorFixedTicks(key, ticksPerBucket)
            : PeriodGeometry.FloorToBucket(new DateTimeOffset(key, TimeSpan.Zero), targetPeriod).UtcTicks;

        var currentBucket = BucketStart(keys[0]);
        aggregator.Reset();
        aggregator.Add(values[0]);
        var bucketCount = 1;

        for (var i = 1; i < keys.Length; i++)
        {
            var bucket = BucketStart(keys[i]);
            if (bucket == currentBucket)
            {
                aggregator.Add(values[i]);
                bucketCount++;
                continue;
            }

            outKeys[outCount] = currentBucket;
            outValues[outCount] = aggregator.Complete(bucketCount);
            outCount++;

            currentBucket = bucket;
            aggregator.Reset();
            aggregator.Add(values[i]);
            bucketCount = 1;
        }

        outKeys[outCount] = currentBucket;
        outValues[outCount] = aggregator.Complete(bucketCount);
        outCount++;

        return new SortedArrayTimeSeries<TOut>(targetPeriod, outKeys, outValues, outCount);
    }

    public static SortedArrayTimeSeries<T> Sum<T>(SortedArrayTimeSeries<T> source, Period targetPeriod)
        where T : struct, INumber<T>
        => Aggregate<T, T, SumAggregator<T>>(source, targetPeriod);

    public static SortedArrayTimeSeries<T> Average<T>(SortedArrayTimeSeries<T> source, Period targetPeriod)
        where T : struct, INumber<T>
        => Aggregate<T, T, AverageAggregator<T>>(source, targetPeriod);

    public static SortedArrayTimeSeries<T> Min<T>(SortedArrayTimeSeries<T> source, Period targetPeriod)
        where T : struct, INumber<T>, IMinMaxValue<T>
        => Aggregate<T, T, MinAggregator<T>>(source, targetPeriod);

    public static SortedArrayTimeSeries<T> Max<T>(SortedArrayTimeSeries<T> source, Period targetPeriod)
        where T : struct, INumber<T>, IMinMaxValue<T>
        => Aggregate<T, T, MaxAggregator<T>>(source, targetPeriod);

    public static SortedArrayTimeSeries<int> Count<T>(SortedArrayTimeSeries<T> source, Period targetPeriod)
        where T : struct, INumber<T>
        => Aggregate<T, int, CountAggregator<T>>(source, targetPeriod);

    public static SortedArrayTimeSeries<T> Resample<T>(SortedArrayTimeSeries<T> source, Period targetPeriod)
        where T : struct, INumber<T>
        => Aggregate<T, T, IdentityAggregator<T>>(source, targetPeriod);

    public static SlotTimeSeries<TOut> Aggregate<TIn, TOut, TAggregator>(
        SlotTimeSeries<TIn> source,
        Period targetPeriod,
        TAggregator aggregator = default)
        where TIn : struct, INumber<TIn>
        where TOut : struct, INumber<TOut>
        where TAggregator : struct, IAggregator<TIn, TOut>
    {
        TimeSeriesOperationPolicy.EnsureExactConcreteAdapter(source, targetPeriod, TimeSeriesResultAdapter.Slot);

        if (source.ExplicitPointCount == 0)
            return new SlotTimeSeries<TOut>(targetPeriod);

        if (PeriodGeometry.TryGetSlotGrouping(source.Period, targetPeriod, out var factor, out var targetOrigin))
            return source.AggregateSlots<TOut, TAggregator>(targetPeriod, factor, targetOrigin, aggregator);

        return AggregateByTimestamp<TIn, TOut, TAggregator>(source, targetPeriod, aggregator);
    }

    public static SlotTimeSeries<T> Sum<T>(SlotTimeSeries<T> source, Period targetPeriod)
        where T : struct, INumber<T>
        => Aggregate<T, T, SumAggregator<T>>(source, targetPeriod);

    public static SlotTimeSeries<T> Average<T>(SlotTimeSeries<T> source, Period targetPeriod)
        where T : struct, INumber<T>
        => Aggregate<T, T, AverageAggregator<T>>(source, targetPeriod);

    public static SlotTimeSeries<T> Min<T>(SlotTimeSeries<T> source, Period targetPeriod)
        where T : struct, INumber<T>, IMinMaxValue<T>
        => Aggregate<T, T, MinAggregator<T>>(source, targetPeriod);

    public static SlotTimeSeries<T> Max<T>(SlotTimeSeries<T> source, Period targetPeriod)
        where T : struct, INumber<T>, IMinMaxValue<T>
        => Aggregate<T, T, MaxAggregator<T>>(source, targetPeriod);

    public static SlotTimeSeries<int> Count<T>(SlotTimeSeries<T> source, Period targetPeriod)
        where T : struct, INumber<T>
        => Aggregate<T, int, CountAggregator<T>>(source, targetPeriod);

    public static SlotTimeSeries<T> Resample<T>(SlotTimeSeries<T> source, Period targetPeriod)
        where T : struct, INumber<T>
        => Aggregate<T, T, IdentityAggregator<T>>(source, targetPeriod);

    public static StepwiseTimeSeries<TOut> Aggregate<TIn, TOut, TAggregator>(
        StepwiseTimeSeries<TIn> source,
        Period targetPeriod,
        TAggregator aggregator = default)
        where TIn : struct, INumber<TIn>
        where TOut : struct, INumber<TOut>
        where TAggregator : struct, IAggregator<TIn, TOut>
    {
        TimeSeriesOperationPolicy.EnsureExactConcreteAdapter(source, targetPeriod, TimeSeriesResultAdapter.BoundedStepwise);
        return AggregateStepwise<TIn, TOut, TAggregator>(source, targetPeriod, aggregator);
    }

    public static StepwiseTimeSeries<T> Sum<T>(StepwiseTimeSeries<T> source, Period targetPeriod)
        where T : struct, INumber<T>
        => Aggregate<T, T, SumAggregator<T>>(source, targetPeriod);

    public static StepwiseTimeSeries<T> Average<T>(StepwiseTimeSeries<T> source, Period targetPeriod)
        where T : struct, INumber<T>
        => Aggregate<T, T, AverageAggregator<T>>(source, targetPeriod);

    public static StepwiseTimeSeries<T> Min<T>(StepwiseTimeSeries<T> source, Period targetPeriod)
        where T : struct, INumber<T>, IMinMaxValue<T>
        => Aggregate<T, T, MinAggregator<T>>(source, targetPeriod);

    public static StepwiseTimeSeries<T> Max<T>(StepwiseTimeSeries<T> source, Period targetPeriod)
        where T : struct, INumber<T>, IMinMaxValue<T>
        => Aggregate<T, T, MaxAggregator<T>>(source, targetPeriod);

    public static StepwiseTimeSeries<int> Count<T>(StepwiseTimeSeries<T> source, Period targetPeriod)
        where T : struct, INumber<T>
        => Aggregate<T, int, CountAggregator<T>>(source, targetPeriod);

    public static StepwiseTimeSeries<T> Resample<T>(StepwiseTimeSeries<T> source, Period targetPeriod)
        where T : struct, INumber<T>
        => Aggregate<T, T, IdentityAggregator<T>>(source, targetPeriod);

    private static (long[] Keys, TOut[] Values) AggregateSparsePoints<TIn, TOut, TAggregator>(
        IEnumerable<TimeSeriesPoint<TIn>> points,
        Period targetPeriod,
        TAggregator aggregator)
        where TIn : struct, INumber<TIn>
        where TOut : struct, INumber<TOut>
        where TAggregator : struct, IAggregator<TIn, TOut>
    {
        using var enumerator = points.GetEnumerator();
        if (!enumerator.MoveNext())
            return (Array.Empty<long>(), Array.Empty<TOut>());

        var keys = new List<long>();
        var values = new List<TOut>();

        var currentBucket = PeriodGeometry.FloorToBucket(enumerator.Current.Timestamp, targetPeriod);
        aggregator.Reset();
        aggregator.Add(enumerator.Current.Value);
        var bucketCount = 1;

        while (enumerator.MoveNext())
        {
            var bucket = PeriodGeometry.FloorToBucket(enumerator.Current.Timestamp, targetPeriod);
            if (bucket == currentBucket)
            {
                aggregator.Add(enumerator.Current.Value);
                bucketCount++;
                continue;
            }

            keys.Add(currentBucket.UtcTicks);
            values.Add(aggregator.Complete(bucketCount));

            currentBucket = bucket;
            aggregator.Reset();
            aggregator.Add(enumerator.Current.Value);
            bucketCount = 1;
        }

        keys.Add(currentBucket.UtcTicks);
        values.Add(aggregator.Complete(bucketCount));
        return ([.. keys], [.. values]);
    }

    private static StepwiseTimeSeries<TOut> AggregateStepwise<TIn, TOut, TAggregator>(
        IBoundedStepwiseTimeSeries<TIn> source,
        Period targetPeriod,
        TAggregator aggregator)
        where TIn : struct, INumber<TIn>
        where TOut : struct, INumber<TOut>
        where TAggregator : struct, IAggregator<TIn, TOut>
    {
        if (targetPeriod == Period.NonStandard)
            throw new NotSupportedException($"Period {targetPeriod} is not supported.");

        var period = source.Period;
        var slot = PeriodGeometry.ToSlot(source.LogicalRangeStart, period);
        var end = PeriodGeometry.ToSlot(source.LogicalRangeEnd, period) + 1;
        var grid = new PeriodGeometry.SlotGrid(targetPeriod, AlignMode.Truncate);
        var lastBucket = grid.ToSlot(source.LogicalRangeEnd);
        var grouped = PeriodGeometry.TryGetSlotGrouping(period, targetPeriod, out var factor, out var origin);
        StepwiseTimeSeries<TOut>? result = null;
        var index = 0;
        var next = slot;
        var value = TIn.Zero;

        while (slot < end)
        {
            // Start at the next observation. Finer grids can have empty intervening
            // buckets, which inherit the previous result through AppendRun.
            var bucket = grid.ToSlot(PeriodGeometry.FromSlot(slot, period));
            var limit = bucket == lastBucket ? end
                : grouped ? origin + (bucket + 1) * factor
                : PeriodGeometry.FirstSlotAtOrAfter(PeriodGeometry.FromSlot(bucket + 1, targetPeriod), period);
            var count = checked((int)(limit - slot));
            TOut output;
            if (typeof(TAggregator) == typeof(CountAggregator<TIn>))
            {
                output = TOut.CreateChecked(count);
                slot = limit;
            }
            else
            {
                aggregator.Reset();
                while (slot < limit)
                {
                    if (slot == next)
                        value = source.ReadRun(slot, ref index, out next);

                    var stop = Math.Min(next, limit);
                    // Preserve addition order, overflow and custom Add side effects.
                    if (aggregator is IIdempotentAggregator)
                        aggregator.Add(value);
                    else
                        for (var i = slot; i < stop; i++)
                            aggregator.Add(value);
                    slot = stop;
                }
                output = aggregator.Complete(count);
            }

            if (result is null)
                result = new StepwiseTimeSeries<TOut>(targetPeriod, PeriodGeometry.FromSlot(bucket, targetPeriod),
                    PeriodGeometry.FromSlot(lastBucket, targetPeriod), output);
            else
                result.AppendRun(bucket, output);
        }

        return result ?? throw new InvalidOperationException("Bounded stepwise aggregation requires at least one bucket.");
    }

    private static SlotTimeSeries<TOut> AggregateByTimestamp<TIn, TOut, TAggregator>(
        SlotTimeSeries<TIn> source,
        Period targetPeriod,
        TAggregator aggregator)
        where TIn : struct, INumber<TIn>
        where TOut : struct, INumber<TOut>
        where TAggregator : struct, IAggregator<TIn, TOut>
    {
        var grid = new PeriodGeometry.SlotGrid(targetPeriod, AlignMode.Truncate);
        var temp = new SortedDictionary<long, (TAggregator Aggregator, int Count)>();
        foreach (var point in source)
        {
            var bucket = grid.ToSlot(point.Timestamp);
            if (!temp.TryGetValue(bucket, out var state))
            {
                state = (aggregator, 0);
                state.Aggregator.Reset();
            }

            state.Aggregator.Add(point.Value);
            state.Count++;
            temp[bucket] = state;
        }

        if (temp.Count == 0)
            return new SlotTimeSeries<TOut>(targetPeriod);

        var resultWindow = new SlotWindow<TOut>(temp.Count);

        foreach (var kvp in temp)
            resultWindow.Set(kvp.Key, kvp.Value.Aggregator.Complete(kvp.Value.Count));

        return new SlotTimeSeries<TOut>(targetPeriod, AlignMode.Strict, resultWindow);
    }
}
