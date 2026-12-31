using System.Numerics;

namespace Aion;

/// <summary>Starts deterministic time-series generators. Configuration methods return new builders.</summary>
public static class TimeSeriesGenerator
{
    /// <summary>Starts a reusable generator for any pattern, with an hourly UTC grid by default.</summary>
    public static TimeSeriesGeneratorBuilder<T> For<T>(Granularity granularity = Granularity.Hour)
        where T : struct, INumber<T> => new TimeSeriesGeneratorBuilder<T>().WithGranularity(granularity);

    /// <summary>Starts a generator that emits deterministic seeded random values.</summary>
    public static TimeSeriesGeneratorBuilder<T> SeededRandom<T>(Granularity granularity = Granularity.Hour)
        where T : struct, INumber<T> => For<T>(granularity);

    /// <summary>Starts a generator that emits the same value at every configured timestamp.</summary>
    public static TimeSeriesGeneratorBuilder<T> Constant<T>(Granularity granularity, T value)
        where T : struct, INumber<T> => For<T>(granularity).Constant(value);

    /// <summary>Starts a generator that emits a deterministic random walk.</summary>
    public static TimeSeriesGeneratorBuilder<T> RandomWalk<T>(Granularity granularity, T initialValue, T volatility)
        where T : struct, INumber<T> => For<T>(granularity).RandomWalk(initialValue, volatility);

    /// <summary>Starts a generator that emits an arithmetic sequence.</summary>
    public static TimeSeriesGeneratorBuilder<T> LinearTrend<T>(Granularity granularity, T initialValue, T step)
        where T : struct, INumber<T> => For<T>(granularity).LinearTrend(initialValue, step);

    /// <summary>Starts a generator that emits levels in fixed-length steps on a sampled grid.</summary>
    public static TimeSeriesGeneratorBuilder<T> StepFunction<T>(Granularity granularity, int stepLength, params T[] values)
        where T : struct, INumber<T> => For<T>(granularity).StepFunction(stepLength, values);

    /// <summary>Starts a generator that emits a sinusoidal seasonal cycle, with optional seeded noise.</summary>
    public static TimeSeriesGeneratorBuilder<T> Seasonal<T>(Granularity granularity, T amplitude, int cycleLength,
        T baseline = default, T noiseAmplitude = default)
        where T : struct, INumber<T> => For<T>(granularity).Seasonal(amplitude, cycleLength, baseline, noiseAmplitude);

    /// <summary>Starts a generator that emits a repeating sawtooth ramp.</summary>
    public static TimeSeriesGeneratorBuilder<T> Sawtooth<T>(Granularity granularity, T amplitude, int cycleLength,
        T baseline = default)
        where T : struct, INumber<T> => For<T>(granularity).Sawtooth(amplitude, cycleLength, baseline);

    /// <summary>Starts a generator that emits a baseline with configured impulses at sample indexes.</summary>
    public static TimeSeriesGeneratorBuilder<T> Impulse<T>(Granularity granularity, T baseline, params (int Index, T Value)[] spikes)
        where T : struct, INumber<T> => For<T>(granularity).Impulse(baseline, spikes);

    /// <summary>Starts a generator on exact, strictly increasing instants without grid alignment.</summary>
    public static TimeSeriesGeneratorBuilder<T> Irregular<T>(params DateTimeOffset[] instants)
        where T : struct, INumber<T> => For<T>().WithInstants(instants);

    /// <summary>
    /// Starts an unbroken regular series at the initial value, applying aligned changes after the start and
    /// through the inclusive end. This is separate from the sampled <see cref="StepFunction{T}"/> pattern.
    /// </summary>
    public static BoundedStepwiseTimeSeriesGeneratorBuilder<T> BoundedStepwise<T>(Granularity granularity,
        DateTimeOffset startInclusive, DateTimeOffset endInclusive, T initialValue,
        params (DateTimeOffset Timestamp, T Value)[] changes)
        where T : struct, INumber<T> => new(granularity, startInclusive, endInclusive, initialValue, changes);

    /// <summary>Starts a generator that omits observations from another generator.</summary>
    public static SparseTimeSeriesGeneratorBuilder<T> Sparse<T>(ITimeSeriesGenerator<T> source)
        where T : struct, INumber<T> => new(source);

    /// <summary>Combines observations at shared instants, retaining the left profile and zone rules.</summary>
    public static ITimeSeriesGenerator<T> Composite<T>(ITimeSeriesGenerator<T> left, ITimeSeriesGenerator<T> right,
        Func<T, T, T> combine)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        ArgumentNullException.ThrowIfNull(combine);
        return new CompositeGenerator<T>(left, right, combine);
    }

    private sealed class CompositeGenerator<T>(ITimeSeriesGenerator<T> left, ITimeSeriesGenerator<T> right,
        Func<T, T, T> combine) : ITimeSeriesGenerator<T> where T : struct, INumber<T>
    {
        public TimeSeries<T> Build() => GenerationComposition.Combine(left.Build(), right.Build(), combine);
    }
}

/// <summary>
/// Materializes deterministic Aion time series. Each build returns a new series.
/// </summary>
public interface ITimeSeriesGenerator<T>
    where T : struct, INumber<T>
{
    /// <summary>
    /// Materializes the configured Aion time series.
    /// </summary>
    TimeSeries<T> Build();
}

/// <summary>
/// Configures deterministic sparse-with-gaps Aion series generation.
/// </summary>
public sealed class SparseTimeSeriesGeneratorBuilder<T> : ITimeSeriesGenerator<T>
    where T : struct, INumber<T>
{
    private readonly ITimeSeriesGenerator<T> _source;
    private int _seed;
    private GenerationGaps _gaps;

    internal SparseTimeSeriesGeneratorBuilder(ITimeSeriesGenerator<T> source)
    {
        if (source is BoundedStepwiseTimeSeriesGeneratorBuilder<T>)
            throw new ArgumentException("Bounded stepwise generation cannot contain gaps.", nameof(source));
        _source = source ?? throw new ArgumentNullException(nameof(source));
    }

    /// <summary>
    /// Sets the deterministic seed used for gap decisions.
    /// </summary>
    public SparseTimeSeriesGeneratorBuilder<T> WithSeed(int seed)
    {
        var builder = Copy();
        builder._seed = seed;
        return builder;
    }

    /// <summary>
    /// Sets the probability that each explicit point will be removed.
    /// </summary>
    public SparseTimeSeriesGeneratorBuilder<T> WithGapProbability(double gapProbability)
    {
        var builder = Copy();
        builder._gaps = _gaps.WithProbability(gapProbability);
        return builder;
    }

    /// <summary>Omits observations in the half-open interval, without shifting the remaining timestamps.</summary>
    public SparseTimeSeriesGeneratorBuilder<T> WithGap(DateTimeOffset startInclusive, DateTimeOffset endExclusive)
    {
        var builder = Copy();
        builder._gaps = _gaps.WithGap(startInclusive, endExclusive);
        return builder;
    }

    private SparseTimeSeriesGeneratorBuilder<T> Copy() => (SparseTimeSeriesGeneratorBuilder<T>)MemberwiseClone();

    /// <summary>
    /// Materializes the configured sparse-with-gaps Aion series.
    /// </summary>
    public TimeSeries<T> Build() => _gaps.BuildSparse(_source.Build(), _seed);
}
