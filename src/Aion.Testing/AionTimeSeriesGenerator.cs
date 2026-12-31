using System.Numerics;

namespace Aion.Testing;

/// <summary>
/// Starts deterministic Aion time-series test data builders.
/// </summary>
public static class AionTimeSeriesGenerator
{
    /// <summary>
    /// Starts a deterministic time-series builder for values of type <typeparamref name="T"/>.
    /// </summary>
    public static AionTimeSeriesGeneratorBuilder<T> For<T>()
        where T : struct, INumber<T> =>
        new();
}

/// <summary>
/// Configures and materializes deterministic Aion time-series instances.
/// </summary>
/// <typeparam name="T">The numeric value type stored in the generated series.</typeparam>
public sealed class AionTimeSeriesGeneratorBuilder<T>
    : ITimeSeriesGenerator<T>
    where T : struct, INumber<T>
{
    private Granularity _granularity = Granularity.Hour;
    private int _count;
    private DateTimeOffset _start;
    private int _seed;
    private TimeSeriesProfile _profile = TimeSeriesProfile.Performance;
    private AionGeneratorKind _kind = AionGeneratorKind.SeededRandom;
    private T _constantValue;
    private T _initialValue;
    private T _volatility = T.One;
    private T _step = T.One;
    private int _stepLength = 1;
    private T[] _stepValues = [T.Zero];
    private T _baseline;
    private T _amplitude = T.One;
    private int _cycleLength = 1;
    private T _noiseAmplitude;
    private Dictionary<int, T> _spikes = [];
    private double? _gapProbability;

    /// <summary>
    /// Sets the granularity used for generated timestamps.
    /// </summary>
    public AionTimeSeriesGeneratorBuilder<T> WithGranularity(Granularity granularity)
    {
        _granularity = granularity;
        return this;
    }

    /// <summary>
    /// Sets the number of generated points.
    /// </summary>
    public AionTimeSeriesGeneratorBuilder<T> WithCount(int count)
    {
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count), "Count must not be negative.");

        _count = count;
        return this;
    }

    /// <summary>
    /// Sets the first generated timestamp.
    /// </summary>
    public AionTimeSeriesGeneratorBuilder<T> StartingAt(DateTimeOffset start)
    {
        _start = start;
        return this;
    }

    /// <summary>
    /// Sets the first generated timestamp.
    /// </summary>
    public AionTimeSeriesGeneratorBuilder<T> WithStart(DateTimeOffset start) => StartingAt(start);

    /// <summary>
    /// Sets the deterministic seed used to generate values.
    /// </summary>
    public AionTimeSeriesGeneratorBuilder<T> WithSeed(int seed)
    {
        _seed = seed;
        return this;
    }

    /// <summary>
    /// Selects the storage profile for a standard granularity.
    /// </summary>
    public AionTimeSeriesGeneratorBuilder<T> WithProfile(TimeSeriesProfile profile)
    {
        _profile = profile;
        return this;
    }

    /// <summary>
    /// Selects constant value generation.
    /// </summary>
    public AionTimeSeriesGeneratorBuilder<T> Constant(T value)
    {
        _kind = AionGeneratorKind.Constant;
        _constantValue = value;
        return this;
    }

    /// <summary>
    /// Selects deterministic random-walk generation.
    /// </summary>
    public AionTimeSeriesGeneratorBuilder<T> RandomWalk(T initialValue, T volatility)
    {
        if (volatility < T.Zero)
            throw new ArgumentOutOfRangeException(nameof(volatility), "Volatility must not be negative.");

        _kind = AionGeneratorKind.RandomWalk;
        _initialValue = initialValue;
        _volatility = volatility;
        return this;
    }

    /// <summary>
    /// Selects linear-trend generation.
    /// </summary>
    public AionTimeSeriesGeneratorBuilder<T> LinearTrend(T initialValue, T step)
    {
        _kind = AionGeneratorKind.LinearTrend;
        _initialValue = initialValue;
        _step = step;
        return this;
    }

    /// <summary>
    /// Selects step-function generation.
    /// </summary>
    public AionTimeSeriesGeneratorBuilder<T> StepFunction(int stepLength, params T[] values)
    {
        if (stepLength <= 0)
            throw new ArgumentOutOfRangeException(nameof(stepLength), "Step length must be positive.");

        if (values.Length == 0)
            throw new ArgumentException("At least one step value is required.", nameof(values));

        _kind = AionGeneratorKind.StepFunction;
        _stepLength = stepLength;
        _stepValues = values.ToArray();
        return this;
    }

    /// <summary>
    /// Selects sinusoidal seasonal generation.
    /// </summary>
    public AionTimeSeriesGeneratorBuilder<T> Seasonal(T amplitude, int cycleLength, T baseline = default, T noiseAmplitude = default)
    {
        if (cycleLength <= 0)
            throw new ArgumentOutOfRangeException(nameof(cycleLength), "Cycle length must be positive.");

        if (noiseAmplitude < T.Zero)
            throw new ArgumentOutOfRangeException(nameof(noiseAmplitude), "Noise amplitude must not be negative.");

        _kind = AionGeneratorKind.Seasonal;
        _amplitude = amplitude;
        _cycleLength = cycleLength;
        _baseline = baseline;
        _noiseAmplitude = noiseAmplitude;
        return this;
    }

    /// <summary>
    /// Selects repeating sawtooth ramp generation.
    /// </summary>
    public AionTimeSeriesGeneratorBuilder<T> Sawtooth(T amplitude, int cycleLength, T baseline = default)
    {
        if (cycleLength <= 0)
            throw new ArgumentOutOfRangeException(nameof(cycleLength), "Cycle length must be positive.");

        _kind = AionGeneratorKind.Sawtooth;
        _amplitude = amplitude;
        _cycleLength = cycleLength;
        _baseline = baseline;
        return this;
    }

    /// <summary>
    /// Selects baseline generation with configured impulse spikes at generated point indexes.
    /// </summary>
    public AionTimeSeriesGeneratorBuilder<T> Impulse(T baseline, params (int Index, T Value)[] spikes)
    {
        if (spikes.Any(spike => spike.Index < 0))
            throw new ArgumentOutOfRangeException(nameof(spikes), "Spike indexes must not be negative.");

        _kind = AionGeneratorKind.Impulse;
        _baseline = baseline;
        _spikes = spikes.ToDictionary(spike => spike.Index, spike => spike.Value);
        return this;
    }

    /// <summary>
    /// Removes explicit points from the selected generator with the configured probability.
    /// </summary>
    public AionTimeSeriesGeneratorBuilder<T> Sparse(double gapProbability)
    {
        if (gapProbability is < 0.0 or > 1.0)
            throw new ArgumentOutOfRangeException(nameof(gapProbability), "Gap probability must be between 0 and 1.");

        _gapProbability = gapProbability;
        return this;
    }

    /// <summary>
    /// Materializes a deterministic Aion time series from the configured values.
    /// </summary>
    public TimeSeries<T> Build()
    {
        var series = TimeSeriesGeneratorBuilderSupport.BuildSeries(_profile, _granularity, _start, _count, CreateStrategy());
        RemoveGaps(series);

        return series;
    }

    private IGeneratorStrategy<T> CreateStrategy() =>
        _kind switch
        {
            AionGeneratorKind.SeededRandom => new SeededRandomGeneratorStrategy<T>(_seed),
            AionGeneratorKind.Constant => new ConstantGeneratorStrategy<T>(_constantValue),
            AionGeneratorKind.RandomWalk => new RandomWalkGeneratorStrategy<T>(_seed, _initialValue, _volatility),
            AionGeneratorKind.LinearTrend => new LinearTrendGeneratorStrategy<T>(_initialValue, _step),
            AionGeneratorKind.StepFunction => new StepFunctionGeneratorStrategy<T>(_stepLength, _stepValues),
            AionGeneratorKind.Seasonal => new SeasonalGeneratorStrategy<T>(
                _seed,
                _amplitude,
                _cycleLength,
                _baseline,
                _noiseAmplitude),
            AionGeneratorKind.Sawtooth => new SawtoothGeneratorStrategy<T>(_amplitude, _cycleLength, _baseline),
            AionGeneratorKind.Impulse => new ImpulseGeneratorStrategy<T>(_baseline, _spikes),
            _ => throw new NotSupportedException($"Generator kind {_kind} is not supported."),
        };

    private void RemoveGaps(TimeSeries<T> series)
    {
        if (_gapProbability is not { } gapProbability)
            return;

        var random = new Random(_seed);
        foreach (var point in series.GetPoints().ToArray())
        {
            if (random.NextDouble() < gapProbability)
                series.Remove(point.Timestamp);
        }
    }
}

internal enum AionGeneratorKind
{
    SeededRandom,
    Constant,
    RandomWalk,
    LinearTrend,
    StepFunction,
    Seasonal,
    Sawtooth,
    Impulse,
}
