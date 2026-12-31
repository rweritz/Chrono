using System.Numerics;

namespace Aion;

/// <summary>Aggregates logical slots, preserving bounded coverage. An output with gaps is rejected.</summary>
public static class StepwiseTimeSeriesAggregation
{
    /// <summary>Resolves boundaries once for repeated aggregation on a compatible grid and window.</summary>
    public static AggregationPlan CreateAggregationPlan<T>(this StepwiseTimeSeries<T> source,
        Granularity targetGranularity, TimeZoneInfo? zone = null) where T : struct, INumber<T> =>
        source.Storage.CreateAggregationPlan(targetGranularity, zone);

    /// <summary>Applies an aggregator to each nonempty bucket using the series calendar.</summary>
    public static StepwiseTimeSeries<TOut> Aggregate<TIn, TOut, TAggregator>(
        this StepwiseTimeSeries<TIn> source, Granularity targetGranularity, TAggregator aggregator = default)
        where TIn : struct, INumber<TIn>
        where TOut : struct, INumber<TOut>
        where TAggregator : struct, IAggregator<TIn, TOut> =>
        source.CalendarId is null
            ? StepwiseTimeSeries<TOut>.FromResult(source.Storage.Aggregate<TIn, TOut, TAggregator>(targetGranularity, aggregator))
            : Aggregate<TIn, TOut, TAggregator>(source, source.CreateAggregationPlan(targetGranularity), aggregator);

    /// <summary>Applies an aggregator to each nonempty bucket in the requested calendar.</summary>
    public static StepwiseTimeSeries<TOut> Aggregate<TIn, TOut, TAggregator>(
        this StepwiseTimeSeries<TIn> source, Granularity targetGranularity, TimeZoneInfo? zone, TAggregator aggregator = default)
        where TIn : struct, INumber<TIn>
        where TOut : struct, INumber<TOut>
        where TAggregator : struct, IAggregator<TIn, TOut> =>
        zone is null
            ? Aggregate<TIn, TOut, TAggregator>(source, targetGranularity, aggregator)
            : Aggregate<TIn, TOut, TAggregator>(source, source.CreateAggregationPlan(targetGranularity, zone), aggregator);

    /// <summary>Applies an aggregator to each nonempty bucket of a compatible plan.</summary>
    public static StepwiseTimeSeries<TOut> Aggregate<TIn, TOut, TAggregator>(
        this StepwiseTimeSeries<TIn> source, AggregationPlan plan, TAggregator aggregator = default)
        where TIn : struct, INumber<TIn>
        where TOut : struct, INumber<TOut>
        where TAggregator : struct, IAggregator<TIn, TOut> =>
        StepwiseTimeSeries<TOut>.FromResult(source.Storage.Aggregate<TIn, TOut, TAggregator>(plan, aggregator), plan);

    /// <summary>Sums logical slots in each nonempty bucket.</summary>
    public static StepwiseTimeSeries<T> Sum<T>(this StepwiseTimeSeries<T> source, Granularity targetGranularity, TimeZoneInfo? zone = null)
        where T : struct, INumber<T>
        => Aggregate<T, T, SumAggregator<T>>(source, targetGranularity, zone);

    /// <summary>Sums logical slots in each nonempty bucket.</summary>
    public static StepwiseTimeSeries<T> Sum<T>(this StepwiseTimeSeries<T> source, AggregationPlan plan)
        where T : struct, INumber<T>
        => Aggregate<T, T, SumAggregator<T>>(source, plan);

    /// <summary>Computes the mean in each nonempty bucket using the input numeric type.</summary>
    public static StepwiseTimeSeries<T> Average<T>(this StepwiseTimeSeries<T> source, Granularity targetGranularity, TimeZoneInfo? zone = null)
        where T : struct, INumber<T>
        => Aggregate<T, T, AverageAggregator<T>>(source, targetGranularity, zone);

    /// <summary>Computes the mean in each nonempty bucket using the input numeric type.</summary>
    public static StepwiseTimeSeries<T> Average<T>(this StepwiseTimeSeries<T> source, AggregationPlan plan)
        where T : struct, INumber<T>
        => Aggregate<T, T, AverageAggregator<T>>(source, plan);

    /// <summary>Returns the lowest observation in each nonempty bucket.</summary>
    public static StepwiseTimeSeries<T> Min<T>(this StepwiseTimeSeries<T> source, Granularity targetGranularity, TimeZoneInfo? zone = null)
        where T : struct, INumber<T>, IMinMaxValue<T>
        => Aggregate<T, T, MinAggregator<T>>(source, targetGranularity, zone);

    /// <summary>Returns the lowest observation in each nonempty bucket.</summary>
    public static StepwiseTimeSeries<T> Min<T>(this StepwiseTimeSeries<T> source, AggregationPlan plan)
        where T : struct, INumber<T>, IMinMaxValue<T>
        => Aggregate<T, T, MinAggregator<T>>(source, plan);

    /// <summary>Returns the highest observation in each nonempty bucket.</summary>
    public static StepwiseTimeSeries<T> Max<T>(this StepwiseTimeSeries<T> source, Granularity targetGranularity, TimeZoneInfo? zone = null)
        where T : struct, INumber<T>, IMinMaxValue<T>
        => Aggregate<T, T, MaxAggregator<T>>(source, targetGranularity, zone);

    /// <summary>Returns the highest observation in each nonempty bucket.</summary>
    public static StepwiseTimeSeries<T> Max<T>(this StepwiseTimeSeries<T> source, AggregationPlan plan)
        where T : struct, INumber<T>, IMinMaxValue<T>
        => Aggregate<T, T, MaxAggregator<T>>(source, plan);

    /// <summary>Counts logical slots in each nonempty bucket.</summary>
    public static StepwiseTimeSeries<int> Count<T>(this StepwiseTimeSeries<T> source, Granularity targetGranularity, TimeZoneInfo? zone = null)
        where T : struct, INumber<T>
        => Aggregate<T, int, CountAggregator<T>>(source, targetGranularity, zone);

    /// <summary>Counts logical slots in each nonempty bucket.</summary>
    public static StepwiseTimeSeries<int> Count<T>(this StepwiseTimeSeries<T> source, AggregationPlan plan)
        where T : struct, INumber<T>
        => Aggregate<T, int, CountAggregator<T>>(source, plan);

    /// <summary>Moves slots to target bucket starts. Multiple values in one bucket throw InvalidOperationException.</summary>
    public static StepwiseTimeSeries<T> Resample<T>(this StepwiseTimeSeries<T> source, Granularity targetGranularity, TimeZoneInfo? zone = null)
        where T : struct, INumber<T>
        => Aggregate<T, T, IdentityAggregator<T>>(source, targetGranularity, zone);

    /// <summary>Moves slots to target bucket starts. Multiple values in one bucket throw InvalidOperationException.</summary>
    public static StepwiseTimeSeries<T> Resample<T>(this StepwiseTimeSeries<T> source, AggregationPlan plan)
        where T : struct, INumber<T>
        => Aggregate<T, T, IdentityAggregator<T>>(source, plan);
}
