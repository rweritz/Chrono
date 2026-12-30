using System.Numerics;
using NodaTime;

namespace Aion.NodaTime;

/// <summary>Aggregates logical slots, preserving bounded coverage. An output with gaps is rejected.</summary>
public static class NodaStepwiseTimeSeriesAggregation
{
    /// <summary>Resolves boundaries once for repeated aggregation on a compatible grid and window.</summary>
    public static AggregationPlan CreateAggregationPlan<T>(this NodaStepwiseTimeSeries<T> source,
        Granularity targetGranularity, DateTimeZone? zone = null) where T : struct, INumber<T> =>
        AggregationPlan.Create(source.Source.Storage, targetGranularity, NodaCalendar.For(zone));

    /// <summary>Applies an aggregator to each nonempty bucket using the series calendar.</summary>
    public static NodaStepwiseTimeSeries<TOut> Aggregate<TIn, TOut, TAggregator>(
        this NodaStepwiseTimeSeries<TIn> source, Granularity targetGranularity, TAggregator aggregator = default)
        where TIn : struct, INumber<TIn>
        where TOut : struct, INumber<TOut>
        where TAggregator : struct, IAggregator<TIn, TOut> =>
        new(StepwiseTimeSeriesAggregation.Aggregate<TIn, TOut, TAggregator>(source.Source, targetGranularity, aggregator));

    /// <summary>Applies an aggregator to each nonempty bucket in the requested calendar.</summary>
    public static NodaStepwiseTimeSeries<TOut> Aggregate<TIn, TOut, TAggregator>(
        this NodaStepwiseTimeSeries<TIn> source, Granularity targetGranularity, DateTimeZone? zone, TAggregator aggregator = default)
        where TIn : struct, INumber<TIn>
        where TOut : struct, INumber<TOut>
        where TAggregator : struct, IAggregator<TIn, TOut> =>
        zone is null
            ? Aggregate<TIn, TOut, TAggregator>(source, targetGranularity, aggregator)
            : Aggregate<TIn, TOut, TAggregator>(source, source.CreateAggregationPlan(targetGranularity, zone), aggregator);

    /// <summary>Applies an aggregator to each nonempty bucket of a compatible plan.</summary>
    public static NodaStepwiseTimeSeries<TOut> Aggregate<TIn, TOut, TAggregator>(
        this NodaStepwiseTimeSeries<TIn> source, AggregationPlan plan, TAggregator aggregator = default)
        where TIn : struct, INumber<TIn>
        where TOut : struct, INumber<TOut>
        where TAggregator : struct, IAggregator<TIn, TOut> =>
        new(StepwiseTimeSeriesAggregation.Aggregate<TIn, TOut, TAggregator>(source.Source, plan, aggregator));

    /// <summary>Sums logical slots in each nonempty bucket.</summary>
    public static NodaStepwiseTimeSeries<T> Sum<T>(this NodaStepwiseTimeSeries<T> source, Granularity targetGranularity, DateTimeZone? zone = null)
        where T : struct, INumber<T>
        => Aggregate<T, T, SumAggregator<T>>(source, targetGranularity, zone);

    /// <summary>Sums logical slots in each nonempty bucket.</summary>
    public static NodaStepwiseTimeSeries<T> Sum<T>(this NodaStepwiseTimeSeries<T> source, AggregationPlan plan)
        where T : struct, INumber<T>
        => Aggregate<T, T, SumAggregator<T>>(source, plan);

    /// <summary>Computes the mean in each nonempty bucket using the input numeric type.</summary>
    public static NodaStepwiseTimeSeries<T> Average<T>(this NodaStepwiseTimeSeries<T> source, Granularity targetGranularity, DateTimeZone? zone = null)
        where T : struct, INumber<T>
        => Aggregate<T, T, AverageAggregator<T>>(source, targetGranularity, zone);

    /// <summary>Computes the mean in each nonempty bucket using the input numeric type.</summary>
    public static NodaStepwiseTimeSeries<T> Average<T>(this NodaStepwiseTimeSeries<T> source, AggregationPlan plan)
        where T : struct, INumber<T>
        => Aggregate<T, T, AverageAggregator<T>>(source, plan);

    /// <summary>Returns the lowest observation in each nonempty bucket.</summary>
    public static NodaStepwiseTimeSeries<T> Min<T>(this NodaStepwiseTimeSeries<T> source, Granularity targetGranularity, DateTimeZone? zone = null)
        where T : struct, INumber<T>, IMinMaxValue<T>
        => Aggregate<T, T, MinAggregator<T>>(source, targetGranularity, zone);

    /// <summary>Returns the lowest observation in each nonempty bucket.</summary>
    public static NodaStepwiseTimeSeries<T> Min<T>(this NodaStepwiseTimeSeries<T> source, AggregationPlan plan)
        where T : struct, INumber<T>, IMinMaxValue<T>
        => Aggregate<T, T, MinAggregator<T>>(source, plan);

    /// <summary>Returns the highest observation in each nonempty bucket.</summary>
    public static NodaStepwiseTimeSeries<T> Max<T>(this NodaStepwiseTimeSeries<T> source, Granularity targetGranularity, DateTimeZone? zone = null)
        where T : struct, INumber<T>, IMinMaxValue<T>
        => Aggregate<T, T, MaxAggregator<T>>(source, targetGranularity, zone);

    /// <summary>Returns the highest observation in each nonempty bucket.</summary>
    public static NodaStepwiseTimeSeries<T> Max<T>(this NodaStepwiseTimeSeries<T> source, AggregationPlan plan)
        where T : struct, INumber<T>, IMinMaxValue<T>
        => Aggregate<T, T, MaxAggregator<T>>(source, plan);

    /// <summary>Counts logical slots in each nonempty bucket.</summary>
    public static NodaStepwiseTimeSeries<int> Count<T>(this NodaStepwiseTimeSeries<T> source, Granularity targetGranularity, DateTimeZone? zone = null)
        where T : struct, INumber<T>
        => Aggregate<T, int, CountAggregator<T>>(source, targetGranularity, zone);

    /// <summary>Counts logical slots in each nonempty bucket.</summary>
    public static NodaStepwiseTimeSeries<int> Count<T>(this NodaStepwiseTimeSeries<T> source, AggregationPlan plan)
        where T : struct, INumber<T>
        => Aggregate<T, int, CountAggregator<T>>(source, plan);

    /// <summary>Moves slots to target bucket starts. Multiple values in one bucket throw InvalidOperationException.</summary>
    public static NodaStepwiseTimeSeries<T> Resample<T>(this NodaStepwiseTimeSeries<T> source, Granularity targetGranularity, DateTimeZone? zone = null)
        where T : struct, INumber<T>
        => Aggregate<T, T, IdentityAggregator<T>>(source, targetGranularity, zone);

    /// <summary>Moves slots to target bucket starts. Multiple values in one bucket throw InvalidOperationException.</summary>
    public static NodaStepwiseTimeSeries<T> Resample<T>(this NodaStepwiseTimeSeries<T> source, AggregationPlan plan)
        where T : struct, INumber<T>
        => Aggregate<T, T, IdentityAggregator<T>>(source, plan);
}
