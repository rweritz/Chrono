using System.Numerics;
using NodaTime;

namespace Aion.NodaTime;

/// <summary>Bucket operations over observations. A missing zone inherits the input calendar or defaults to UTC.</summary>
public static class NodaTimeSeriesAggregation
{
    /// <summary>Resolves boundaries once for repeated aggregation on a compatible grid and window.
    /// An omitted zone inherits the source calendar; a UTC-equivalent zone explicitly selects UTC.</summary>
    public static AggregationPlan CreateAggregationPlan<T>(this NodaTimeSeries<T> source,
        Granularity targetGranularity, DateTimeZone? zone = null) where T : struct, INumber<T> =>
        AggregationPlan.Create(source.Source, targetGranularity, zone is null ? source.Source.Calendar : NodaCalendar.For(zone));

    /// <summary>Applies an aggregator to each nonempty bucket using the series calendar.</summary>
    public static NodaTimeSeries<TOut> Aggregate<TIn, TOut, TAggregator>(
        this NodaTimeSeries<TIn> source, Granularity targetGranularity, TAggregator aggregator = default)
        where TIn : struct, INumber<TIn>
        where TOut : struct, INumber<TOut>
        where TAggregator : struct, IAggregator<TIn, TOut> =>
        new(TimeSeriesAggregation.Aggregate<TIn, TOut, TAggregator>(source.Source, targetGranularity, aggregator));

    /// <summary>Applies an aggregator to each nonempty bucket in the requested calendar.</summary>
    public static NodaTimeSeries<TOut> Aggregate<TIn, TOut, TAggregator>(
        this NodaTimeSeries<TIn> source, Granularity targetGranularity, DateTimeZone? zone, TAggregator aggregator = default)
        where TIn : struct, INumber<TIn>
        where TOut : struct, INumber<TOut>
        where TAggregator : struct, IAggregator<TIn, TOut> =>
        zone is null
            ? Aggregate<TIn, TOut, TAggregator>(source, targetGranularity, aggregator)
            : Aggregate<TIn, TOut, TAggregator>(source, source.CreateAggregationPlan(targetGranularity, zone), aggregator);

    /// <summary>Applies an aggregator to each nonempty bucket of a compatible plan.</summary>
    public static NodaTimeSeries<TOut> Aggregate<TIn, TOut, TAggregator>(
        this NodaTimeSeries<TIn> source, AggregationPlan plan, TAggregator aggregator = default)
        where TIn : struct, INumber<TIn>
        where TOut : struct, INumber<TOut>
        where TAggregator : struct, IAggregator<TIn, TOut> =>
        new(TimeSeriesAggregation.Aggregate<TIn, TOut, TAggregator>(source.Source, plan, aggregator));

    /// <summary>Sums the observations in each nonempty bucket.</summary>
    public static NodaTimeSeries<T> Sum<T>(this NodaTimeSeries<T> source, Granularity targetGranularity, DateTimeZone? zone = null)
        where T : struct, INumber<T>
        => Aggregate<T, T, SumAggregator<T>>(source, targetGranularity, zone);

    /// <summary>Sums the observations in each nonempty bucket.</summary>
    public static NodaTimeSeries<T> Sum<T>(this NodaTimeSeries<T> source, AggregationPlan plan)
        where T : struct, INumber<T>
        => Aggregate<T, T, SumAggregator<T>>(source, plan);

    /// <summary>Computes the mean in each nonempty bucket using the input numeric type.</summary>
    public static NodaTimeSeries<T> Average<T>(this NodaTimeSeries<T> source, Granularity targetGranularity, DateTimeZone? zone = null)
        where T : struct, INumber<T>
        => Aggregate<T, T, AverageAggregator<T>>(source, targetGranularity, zone);

    /// <summary>Computes the mean in each nonempty bucket using the input numeric type.</summary>
    public static NodaTimeSeries<T> Average<T>(this NodaTimeSeries<T> source, AggregationPlan plan)
        where T : struct, INumber<T>
        => Aggregate<T, T, AverageAggregator<T>>(source, plan);

    /// <summary>Returns the lowest observation in each nonempty bucket.</summary>
    public static NodaTimeSeries<T> Min<T>(this NodaTimeSeries<T> source, Granularity targetGranularity, DateTimeZone? zone = null)
        where T : struct, INumber<T>, IMinMaxValue<T>
        => Aggregate<T, T, MinAggregator<T>>(source, targetGranularity, zone);

    /// <summary>Returns the lowest observation in each nonempty bucket.</summary>
    public static NodaTimeSeries<T> Min<T>(this NodaTimeSeries<T> source, AggregationPlan plan)
        where T : struct, INumber<T>, IMinMaxValue<T>
        => Aggregate<T, T, MinAggregator<T>>(source, plan);

    /// <summary>Returns the highest observation in each nonempty bucket.</summary>
    public static NodaTimeSeries<T> Max<T>(this NodaTimeSeries<T> source, Granularity targetGranularity, DateTimeZone? zone = null)
        where T : struct, INumber<T>, IMinMaxValue<T>
        => Aggregate<T, T, MaxAggregator<T>>(source, targetGranularity, zone);

    /// <summary>Returns the highest observation in each nonempty bucket.</summary>
    public static NodaTimeSeries<T> Max<T>(this NodaTimeSeries<T> source, AggregationPlan plan)
        where T : struct, INumber<T>, IMinMaxValue<T>
        => Aggregate<T, T, MaxAggregator<T>>(source, plan);

    /// <summary>Counts present observations in each nonempty bucket.</summary>
    public static NodaTimeSeries<int> Count<T>(this NodaTimeSeries<T> source, Granularity targetGranularity, DateTimeZone? zone = null)
        where T : struct, INumber<T>
        => Aggregate<T, int, CountAggregator<T>>(source, targetGranularity, zone);

    /// <summary>Counts present observations in each nonempty bucket.</summary>
    public static NodaTimeSeries<int> Count<T>(this NodaTimeSeries<T> source, AggregationPlan plan)
        where T : struct, INumber<T>
        => Aggregate<T, int, CountAggregator<T>>(source, plan);

    /// <summary>Moves observations to target bucket starts. Multiple values in one bucket throw InvalidOperationException.</summary>
    public static NodaTimeSeries<T> Resample<T>(this NodaTimeSeries<T> source, Granularity targetGranularity, DateTimeZone? zone = null)
        where T : struct, INumber<T>
        => Aggregate<T, T, IdentityAggregator<T>>(source, targetGranularity, zone);

    /// <summary>Moves observations to target bucket starts. Multiple values in one bucket throw InvalidOperationException.</summary>
    public static NodaTimeSeries<T> Resample<T>(this NodaTimeSeries<T> source, AggregationPlan plan)
        where T : struct, INumber<T>
        => Aggregate<T, T, IdentityAggregator<T>>(source, plan);
}
