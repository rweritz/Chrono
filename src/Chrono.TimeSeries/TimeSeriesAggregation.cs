using System.Numerics;

namespace Chrono.TimeSeries;

/// <summary>UTC bucket operations over explicit observations. Empty buckets are omitted.</summary>
public static class TimeSeriesAggregation
{
    /// <summary>Runs the supplied aggregator over each nonempty bucket in chronological order.</summary>
    public static TimeSeries<TOut> Aggregate<TIn, TOut, TAggregator>(
        this TimeSeries<TIn> source, Granularity targetPeriod, TAggregator aggregator = default)
        where TIn : struct, INumber<TIn>
        where TOut : struct, INumber<TOut>
        where TAggregator : struct, IAggregator<TIn, TOut>
        => source.Aggregate<TOut, TAggregator>(targetPeriod, aggregator);

    /// <summary>Sums the observations in each nonempty bucket.</summary>
    public static TimeSeries<T> Sum<T>(this TimeSeries<T> source, Granularity targetPeriod)
        where T : struct, INumber<T>
        => Aggregate<T, T, SumAggregator<T>>(source, targetPeriod);

    /// <summary>Computes the mean in each nonempty bucket using the input numeric type.</summary>
    public static TimeSeries<T> Average<T>(this TimeSeries<T> source, Granularity targetPeriod)
        where T : struct, INumber<T>
        => Aggregate<T, T, AverageAggregator<T>>(source, targetPeriod);

    /// <summary>Returns the lowest observation in each nonempty bucket.</summary>
    public static TimeSeries<T> Min<T>(this TimeSeries<T> source, Granularity targetPeriod)
        where T : struct, INumber<T>, IMinMaxValue<T>
        => Aggregate<T, T, MinAggregator<T>>(source, targetPeriod);

    /// <summary>Returns the highest observation in each nonempty bucket.</summary>
    public static TimeSeries<T> Max<T>(this TimeSeries<T> source, Granularity targetPeriod)
        where T : struct, INumber<T>, IMinMaxValue<T>
        => Aggregate<T, T, MaxAggregator<T>>(source, targetPeriod);

    /// <summary>Counts present observations in each nonempty bucket.</summary>
    public static TimeSeries<int> Count<T>(this TimeSeries<T> source, Granularity targetPeriod)
        where T : struct, INumber<T>
        => Aggregate<T, int, CountAggregator<T>>(source, targetPeriod);

    /// <summary>Moves observations to target bucket starts. Multiple values in one bucket throw InvalidOperationException.</summary>
    public static TimeSeries<T> Resample<T>(this TimeSeries<T> source, Granularity targetPeriod)
        where T : struct, INumber<T>
        => Aggregate<T, T, IdentityAggregator<T>>(source, targetPeriod);
}
