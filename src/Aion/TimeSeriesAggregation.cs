using System.Numerics;

namespace Aion;

/// <summary>Bucket operations over explicit observations. Empty buckets are omitted.</summary>
public static class TimeSeriesAggregation
{
    /// <summary>Runs the supplied aggregator over each nonempty bucket in chronological order.</summary>
    public static TimeSeries<TOut> Aggregate<TIn, TOut, TAggregator>(
        this TimeSeries<TIn> source, Granularity targetGranularity, TAggregator aggregator = default)
        where TIn : struct, INumber<TIn>
        where TOut : struct, INumber<TOut>
        where TAggregator : struct, IAggregator<TIn, TOut>
        => source.Aggregate<TOut, TAggregator>(targetGranularity, aggregator);

    /// <summary>Resolves boundaries once for repeated aggregation on a compatible grid and window.
    /// An omitted zone inherits the source calendar; a UTC-equivalent zone explicitly selects UTC.</summary>
    public static AggregationPlan CreateAggregationPlan<T>(this TimeSeries<T> source,
        Granularity targetGranularity, TimeZoneInfo? zone = null) where T : struct, INumber<T> =>
        AggregationPlan.Create(source, targetGranularity, zone is null ? source.Calendar : NativeCalendar.For(zone));

    /// <summary>Runs a custom aggregator using the requested calendar.</summary>
    public static TimeSeries<TOut> Aggregate<TIn, TOut, TAggregator>(
        this TimeSeries<TIn> source, Granularity targetGranularity, TimeZoneInfo? zone, TAggregator aggregator = default)
        where TIn : struct, INumber<TIn>
        where TOut : struct, INumber<TOut>
        where TAggregator : struct, IAggregator<TIn, TOut> =>
        zone is null ? source.Aggregate<TOut, TAggregator>(targetGranularity, aggregator)
            : source.Execute<TOut, TAggregator>(source.CreateAggregationPlan(targetGranularity, zone), aggregator);

    /// <summary>Runs a custom aggregator on the nonempty buckets of a compatible plan.</summary>
    public static TimeSeries<TOut> Aggregate<TIn, TOut, TAggregator>(
        this TimeSeries<TIn> source, AggregationPlan plan, TAggregator aggregator = default)
        where TIn : struct, INumber<TIn>
        where TOut : struct, INumber<TOut>
        where TAggregator : struct, IAggregator<TIn, TOut>
        => source.Execute<TOut, TAggregator>(plan, aggregator);

    /// <summary>Sums the observations in each nonempty bucket.</summary>
    public static TimeSeries<T> Sum<T>(this TimeSeries<T> source, Granularity targetGranularity)
        where T : struct, INumber<T>
        => Aggregate<T, T, SumAggregator<T>>(source, targetGranularity);

    /// <summary>Sums the observations in each nonempty bucket.</summary>
    public static TimeSeries<T> Sum<T>(this TimeSeries<T> source, Granularity targetGranularity, TimeZoneInfo? zone)
        where T : struct, INumber<T>
        => Aggregate<T, T, SumAggregator<T>>(source, targetGranularity, zone);

    /// <summary>Sums the observations in each nonempty bucket.</summary>
    public static TimeSeries<T> Sum<T>(this TimeSeries<T> source, AggregationPlan plan)
        where T : struct, INumber<T>
        => Aggregate<T, T, SumAggregator<T>>(source, plan);

    /// <summary>Computes the mean in each nonempty bucket using the input numeric type.</summary>
    public static TimeSeries<T> Average<T>(this TimeSeries<T> source, Granularity targetGranularity)
        where T : struct, INumber<T>
        => Aggregate<T, T, AverageAggregator<T>>(source, targetGranularity);

    /// <summary>Computes the mean in each nonempty bucket using the input numeric type.</summary>
    public static TimeSeries<T> Average<T>(this TimeSeries<T> source, Granularity targetGranularity, TimeZoneInfo? zone)
        where T : struct, INumber<T>
        => Aggregate<T, T, AverageAggregator<T>>(source, targetGranularity, zone);

    /// <summary>Computes the mean in each nonempty bucket using the input numeric type.</summary>
    public static TimeSeries<T> Average<T>(this TimeSeries<T> source, AggregationPlan plan)
        where T : struct, INumber<T>
        => Aggregate<T, T, AverageAggregator<T>>(source, plan);

    /// <summary>Returns the lowest observation in each nonempty bucket.</summary>
    public static TimeSeries<T> Min<T>(this TimeSeries<T> source, Granularity targetGranularity)
        where T : struct, INumber<T>, IMinMaxValue<T>
        => Aggregate<T, T, MinAggregator<T>>(source, targetGranularity);

    /// <summary>Returns the lowest observation in each nonempty bucket.</summary>
    public static TimeSeries<T> Min<T>(this TimeSeries<T> source, Granularity targetGranularity, TimeZoneInfo? zone)
        where T : struct, INumber<T>, IMinMaxValue<T>
        => Aggregate<T, T, MinAggregator<T>>(source, targetGranularity, zone);

    /// <summary>Returns the lowest observation in each nonempty bucket.</summary>
    public static TimeSeries<T> Min<T>(this TimeSeries<T> source, AggregationPlan plan)
        where T : struct, INumber<T>, IMinMaxValue<T>
        => Aggregate<T, T, MinAggregator<T>>(source, plan);

    /// <summary>Returns the highest observation in each nonempty bucket.</summary>
    public static TimeSeries<T> Max<T>(this TimeSeries<T> source, Granularity targetGranularity)
        where T : struct, INumber<T>, IMinMaxValue<T>
        => Aggregate<T, T, MaxAggregator<T>>(source, targetGranularity);

    /// <summary>Returns the highest observation in each nonempty bucket.</summary>
    public static TimeSeries<T> Max<T>(this TimeSeries<T> source, Granularity targetGranularity, TimeZoneInfo? zone)
        where T : struct, INumber<T>, IMinMaxValue<T>
        => Aggregate<T, T, MaxAggregator<T>>(source, targetGranularity, zone);

    /// <summary>Returns the highest observation in each nonempty bucket.</summary>
    public static TimeSeries<T> Max<T>(this TimeSeries<T> source, AggregationPlan plan)
        where T : struct, INumber<T>, IMinMaxValue<T>
        => Aggregate<T, T, MaxAggregator<T>>(source, plan);

    /// <summary>Counts present observations in each nonempty bucket.</summary>
    public static TimeSeries<int> Count<T>(this TimeSeries<T> source, Granularity targetGranularity)
        where T : struct, INumber<T>
        => Aggregate<T, int, CountAggregator<T>>(source, targetGranularity);

    /// <summary>Counts present observations in each nonempty bucket.</summary>
    public static TimeSeries<int> Count<T>(this TimeSeries<T> source, Granularity targetGranularity, TimeZoneInfo? zone)
        where T : struct, INumber<T>
        => Aggregate<T, int, CountAggregator<T>>(source, targetGranularity, zone);

    /// <summary>Counts present observations in each nonempty bucket.</summary>
    public static TimeSeries<int> Count<T>(this TimeSeries<T> source, AggregationPlan plan)
        where T : struct, INumber<T>
        => Aggregate<T, int, CountAggregator<T>>(source, plan);

    /// <summary>Moves observations to target bucket starts. Multiple values in one bucket throw InvalidOperationException.</summary>
    public static TimeSeries<T> Resample<T>(this TimeSeries<T> source, Granularity targetGranularity)
        where T : struct, INumber<T>
        => Aggregate<T, T, IdentityAggregator<T>>(source, targetGranularity);

    /// <summary>Moves observations to target bucket starts. Multiple values in one bucket throw InvalidOperationException.</summary>
    public static TimeSeries<T> Resample<T>(this TimeSeries<T> source, Granularity targetGranularity, TimeZoneInfo? zone)
        where T : struct, INumber<T>
        => Aggregate<T, T, IdentityAggregator<T>>(source, targetGranularity, zone);

    /// <summary>Moves observations to target bucket starts. Multiple values in one bucket throw InvalidOperationException.</summary>
    public static TimeSeries<T> Resample<T>(this TimeSeries<T> source, AggregationPlan plan)
        where T : struct, INumber<T>
        => Aggregate<T, T, IdentityAggregator<T>>(source, plan);
}
