using System.Numerics;

namespace Aion.Generation;

/// <summary>
/// Starts deterministic Aion time-series data generators. Configuration methods return new builders.
/// </summary>
public static class TimeSeriesGenerator
{
    /// <summary>Starts a reusable generator for any pattern, with an hourly UTC grid by default.</summary>
    public static AionTimeSeriesGeneratorBuilder<T> For<T>(Granularity granularity = Granularity.Hour)
        where T : struct, INumber<T> =>
        AionTimeSeriesGenerator.For<T>().WithGranularity(granularity);

    /// <summary>Starts a generator that emits deterministic seeded random values.</summary>
    public static AionTimeSeriesGeneratorBuilder<T> SeededRandom<T>(Granularity granularity = Granularity.Hour)
        where T : struct, INumber<T> => For<T>(granularity);

    /// <summary>Starts a generator on exact, strictly increasing instants without grid alignment.</summary>
    public static AionTimeSeriesGeneratorBuilder<T> Irregular<T>(params DateTimeOffset[] instants)
        where T : struct, INumber<T> => For<T>().WithInstants(instants);

    /// <summary>
    /// Starts an unbroken regular series at the initial value, applying aligned changes after the start and
    /// through the inclusive end. This is separate from the sampled <see cref="StepFunction{T}"/> pattern.
    /// </summary>
    public static BoundedStepwiseTimeSeriesGeneratorBuilder<T> BoundedStepwise<T>(Granularity granularity,
        DateTimeOffset startInclusive, DateTimeOffset endInclusive, T initialValue,
        params (DateTimeOffset Timestamp, T Value)[] changes)
        where T : struct, INumber<T> => new(granularity, startInclusive, endInclusive, initialValue, changes);

    /// <summary>
    /// Starts a generator that emits the same value at every configured timestamp.
    /// </summary>
    public static ConstantTimeSeriesGeneratorBuilder<T> Constant<T>(Granularity granularity)
        where T : struct, INumber<T> =>
        new(granularity);

    /// <summary>
    /// Starts a generator that emits a deterministic random walk.
    /// </summary>
    public static RandomWalkTimeSeriesGeneratorBuilder<T> RandomWalk<T>(Granularity granularity)
        where T : struct, INumber<T> =>
        new(granularity);

    /// <summary>
    /// Starts a generator that emits an arithmetic sequence.
    /// </summary>
    public static LinearTrendTimeSeriesGeneratorBuilder<T> LinearTrend<T>(Granularity granularity)
        where T : struct, INumber<T> =>
        new(granularity);

    /// <summary>
    /// Starts a generator that emits configured values in fixed-length steps.
    /// </summary>
    public static StepFunctionTimeSeriesGeneratorBuilder<T> StepFunction<T>(Granularity granularity)
        where T : struct, INumber<T> =>
        new(granularity);

    /// <summary>
    /// Starts a generator that emits a sinusoidal seasonal cycle.
    /// </summary>
    public static SeasonalTimeSeriesGeneratorBuilder<T> Seasonal<T>(Granularity granularity)
        where T : struct, INumber<T> =>
        new(granularity);

    /// <summary>
    /// Starts a generator that emits a repeating sawtooth ramp.
    /// </summary>
    public static SawtoothTimeSeriesGeneratorBuilder<T> Sawtooth<T>(Granularity granularity)
        where T : struct, INumber<T> =>
        new(granularity);

    /// <summary>
    /// Starts a generator that emits a baseline with configured impulse spikes.
    /// </summary>
    public static ImpulseTimeSeriesGeneratorBuilder<T> Impulse<T>(Granularity granularity)
        where T : struct, INumber<T> =>
        new(granularity);

    /// <summary>
    /// Starts a generator that removes explicit points from another generator.
    /// </summary>
    public static SparseTimeSeriesGeneratorBuilder<T> Sparse<T>(ITimeSeriesGenerator<T> source)
        where T : struct, INumber<T> =>
        new(source);

    /// <summary>
    /// Combines observations at shared instants, retaining the left profile and zone rules.
    /// </summary>
    public static CompositeTimeSeriesGeneratorBuilder<T> Composite<T>(
        ITimeSeriesGenerator<T> left,
        ITimeSeriesGenerator<T> right,
        Func<T, T, T> combine)
        where T : struct, INumber<T> =>
        new(left, right, combine);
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
/// Configures deterministic constant Aion time series generation.
/// </summary>
public sealed class ConstantTimeSeriesGeneratorBuilder<T>
    : ITimeSeriesGenerator<T>
    where T : struct, INumber<T>
{
    private readonly Granularity _granularity;
    private DateTimeOffset _start;
    private int _count;
    private T _value;
    private TimeSeriesProfile _profile = TimeSeriesProfile.Performance;

    internal ConstantTimeSeriesGeneratorBuilder(Granularity granularity)
    {
        _granularity = granularity;
    }

    /// <summary>
    /// Sets the first generated timestamp.
    /// </summary>
    public ConstantTimeSeriesGeneratorBuilder<T> WithStart(DateTimeOffset start)
    {
        var builder = Copy();
        builder._start = start;
        return builder;
    }

    /// <summary>
    /// Sets the number of generated timestamps.
    /// </summary>
    public ConstantTimeSeriesGeneratorBuilder<T> WithCount(int count)
    {
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count), "Count must not be negative.");

        var builder = Copy();
        builder._count = count;
        return builder;
    }

    /// <summary>
    /// Sets the value emitted at every generated timestamp.
    /// </summary>
    public ConstantTimeSeriesGeneratorBuilder<T> WithValue(T value)
    {
        var builder = Copy();
        builder._value = value;
        return builder;
    }

    /// <summary>
    /// Selects the storage profile for a standard granularity.
    /// </summary>
    public ConstantTimeSeriesGeneratorBuilder<T> WithProfile(TimeSeriesProfile profile)
    {
        var builder = Copy();
        builder._profile = profile;
        return builder;
    }

    private ConstantTimeSeriesGeneratorBuilder<T> Copy() => (ConstantTimeSeriesGeneratorBuilder<T>)MemberwiseClone();

    /// <summary>
    /// Materializes the configured Aion time series.
    /// </summary>
    public TimeSeries<T> Build()
    {
        return TimeSeriesGeneratorBuilderSupport.BuildSeries(
            _profile,
            _granularity,
            _start,
            _count,
            new ConstantGeneratorStrategy<T>(_value));
    }
}

/// <summary>
/// Configures deterministic random-walk Aion time series generation.
/// </summary>
public sealed class RandomWalkTimeSeriesGeneratorBuilder<T>
    : ITimeSeriesGenerator<T>
    where T : struct, INumber<T>
{
    private readonly Granularity _granularity;
    private DateTimeOffset _start;
    private int _count;
    private int _seed;
    private T _initialValue;
    private T _volatility = T.One;
    private TimeSeriesProfile _profile = TimeSeriesProfile.Performance;

    internal RandomWalkTimeSeriesGeneratorBuilder(Granularity granularity)
    {
        _granularity = granularity;
    }

    /// <summary>
    /// Sets the first generated timestamp.
    /// </summary>
    public RandomWalkTimeSeriesGeneratorBuilder<T> WithStart(DateTimeOffset start)
    {
        var builder = Copy();
        builder._start = start;
        return builder;
    }

    /// <summary>
    /// Sets the number of generated timestamps.
    /// </summary>
    public RandomWalkTimeSeriesGeneratorBuilder<T> WithCount(int count)
    {
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count), "Count must not be negative.");

        var builder = Copy();
        builder._count = count;
        return builder;
    }

    /// <summary>
    /// Sets the deterministic seed used for random walk steps.
    /// </summary>
    public RandomWalkTimeSeriesGeneratorBuilder<T> WithSeed(int seed)
    {
        var builder = Copy();
        builder._seed = seed;
        return builder;
    }

    /// <summary>
    /// Sets the first random-walk value.
    /// </summary>
    public RandomWalkTimeSeriesGeneratorBuilder<T> WithInitialValue(T initialValue)
    {
        var builder = Copy();
        builder._initialValue = initialValue;
        return builder;
    }

    /// <summary>
    /// Sets the maximum absolute size of each generated step.
    /// </summary>
    public RandomWalkTimeSeriesGeneratorBuilder<T> WithVolatility(T volatility)
    {
        if (volatility < T.Zero)
            throw new ArgumentOutOfRangeException(nameof(volatility), "Volatility must not be negative.");

        var builder = Copy();
        builder._volatility = volatility;
        return builder;
    }

    /// <summary>
    /// Selects the storage profile for a standard granularity.
    /// </summary>
    public RandomWalkTimeSeriesGeneratorBuilder<T> WithProfile(TimeSeriesProfile profile)
    {
        var builder = Copy();
        builder._profile = profile;
        return builder;
    }

    private RandomWalkTimeSeriesGeneratorBuilder<T> Copy() => (RandomWalkTimeSeriesGeneratorBuilder<T>)MemberwiseClone();

    /// <summary>
    /// Materializes the configured Aion time series.
    /// </summary>
    public TimeSeries<T> Build()
    {
        return TimeSeriesGeneratorBuilderSupport.BuildSeries(
            _profile,
            _granularity,
            _start,
            _count,
            new RandomWalkGeneratorStrategy<T>(_seed, _initialValue, _volatility));
    }
}

/// <summary>
/// Configures deterministic linear-trend Aion time series generation.
/// </summary>
public sealed class LinearTrendTimeSeriesGeneratorBuilder<T>
    : ITimeSeriesGenerator<T>
    where T : struct, INumber<T>
{
    private readonly Granularity _granularity;
    private DateTimeOffset _start;
    private int _count;
    private T _initialValue;
    private T _step = T.One;
    private TimeSeriesProfile _profile = TimeSeriesProfile.Performance;

    internal LinearTrendTimeSeriesGeneratorBuilder(Granularity granularity)
    {
        _granularity = granularity;
    }

    /// <summary>
    /// Sets the first generated timestamp.
    /// </summary>
    public LinearTrendTimeSeriesGeneratorBuilder<T> WithStart(DateTimeOffset start)
    {
        var builder = Copy();
        builder._start = start;
        return builder;
    }

    /// <summary>
    /// Sets the number of generated timestamps.
    /// </summary>
    public LinearTrendTimeSeriesGeneratorBuilder<T> WithCount(int count)
    {
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count), "Count must not be negative.");

        var builder = Copy();
        builder._count = count;
        return builder;
    }

    /// <summary>
    /// Sets the first trend value.
    /// </summary>
    public LinearTrendTimeSeriesGeneratorBuilder<T> WithInitialValue(T initialValue)
    {
        var builder = Copy();
        builder._initialValue = initialValue;
        return builder;
    }

    /// <summary>
    /// Sets the value added at each generated timestamp.
    /// </summary>
    public LinearTrendTimeSeriesGeneratorBuilder<T> WithStep(T step)
    {
        var builder = Copy();
        builder._step = step;
        return builder;
    }

    /// <summary>
    /// Selects the storage profile for a standard granularity.
    /// </summary>
    public LinearTrendTimeSeriesGeneratorBuilder<T> WithProfile(TimeSeriesProfile profile)
    {
        var builder = Copy();
        builder._profile = profile;
        return builder;
    }

    private LinearTrendTimeSeriesGeneratorBuilder<T> Copy() => (LinearTrendTimeSeriesGeneratorBuilder<T>)MemberwiseClone();

    /// <summary>
    /// Materializes the configured Aion time series.
    /// </summary>
    public TimeSeries<T> Build()
    {
        return TimeSeriesGeneratorBuilderSupport.BuildSeries(
            _profile,
            _granularity,
            _start,
            _count,
            new LinearTrendGeneratorStrategy<T>(_initialValue, _step));
    }
}

/// <summary>
/// Configures deterministic step-function Aion time series generation.
/// </summary>
public sealed class StepFunctionTimeSeriesGeneratorBuilder<T>
    : ITimeSeriesGenerator<T>
    where T : struct, INumber<T>
{
    private readonly Granularity _granularity;
    private DateTimeOffset _start;
    private int _count;
    private int _stepLength = 1;
    private T[] _values = [T.Zero];
    private TimeSeriesProfile _profile = TimeSeriesProfile.Performance;

    internal StepFunctionTimeSeriesGeneratorBuilder(Granularity granularity)
    {
        _granularity = granularity;
    }

    /// <summary>
    /// Sets the first generated timestamp.
    /// </summary>
    public StepFunctionTimeSeriesGeneratorBuilder<T> WithStart(DateTimeOffset start)
    {
        var builder = Copy();
        builder._start = start;
        return builder;
    }

    /// <summary>
    /// Sets the number of generated timestamps.
    /// </summary>
    public StepFunctionTimeSeriesGeneratorBuilder<T> WithCount(int count)
    {
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count), "Count must not be negative.");

        var builder = Copy();
        builder._count = count;
        return builder;
    }

    /// <summary>
    /// Sets the step levels used in order.
    /// </summary>
    public StepFunctionTimeSeriesGeneratorBuilder<T> WithValues(params T[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Length == 0)
            throw new ArgumentException("At least one step value is required.", nameof(values));

        var builder = Copy();
        builder._values = values.ToArray();
        return builder;
    }

    /// <summary>
    /// Sets how many generated timestamps each level lasts.
    /// </summary>
    public StepFunctionTimeSeriesGeneratorBuilder<T> WithStepLength(int stepLength)
    {
        if (stepLength <= 0)
            throw new ArgumentOutOfRangeException(nameof(stepLength), "Step length must be positive.");

        var builder = Copy();
        builder._stepLength = stepLength;
        return builder;
    }

    /// <summary>
    /// Selects the storage profile for a standard granularity.
    /// </summary>
    public StepFunctionTimeSeriesGeneratorBuilder<T> WithProfile(TimeSeriesProfile profile)
    {
        var builder = Copy();
        builder._profile = profile;
        return builder;
    }

    private StepFunctionTimeSeriesGeneratorBuilder<T> Copy() => (StepFunctionTimeSeriesGeneratorBuilder<T>)MemberwiseClone();

    /// <summary>
    /// Materializes the configured Aion time series.
    /// </summary>
    public TimeSeries<T> Build()
    {
        return TimeSeriesGeneratorBuilderSupport.BuildSeries(
            _profile,
            _granularity,
            _start,
            _count,
            new StepFunctionGeneratorStrategy<T>(_stepLength, _values));
    }
}

/// <summary>
/// Configures deterministic seasonal Aion time series generation.
/// </summary>
public sealed class SeasonalTimeSeriesGeneratorBuilder<T>
    : ITimeSeriesGenerator<T>
    where T : struct, INumber<T>
{
    private readonly Granularity _granularity;
    private DateTimeOffset _start;
    private int _count;
    private int _seed;
    private T _amplitude = T.One;
    private int _cycleLength = 1;
    private T _baseline;
    private T _noiseAmplitude;
    private TimeSeriesProfile _profile = TimeSeriesProfile.Performance;

    internal SeasonalTimeSeriesGeneratorBuilder(Granularity granularity)
    {
        _granularity = granularity;
    }

    /// <summary>
    /// Sets the first generated timestamp.
    /// </summary>
    public SeasonalTimeSeriesGeneratorBuilder<T> WithStart(DateTimeOffset start)
    {
        var builder = Copy();
        builder._start = start;
        return builder;
    }

    /// <summary>
    /// Sets the number of generated timestamps.
    /// </summary>
    public SeasonalTimeSeriesGeneratorBuilder<T> WithCount(int count)
    {
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count), "Count must not be negative.");

        var builder = Copy();
        builder._count = count;
        return builder;
    }

    /// <summary>
    /// Sets the deterministic seed used for optional seasonal noise.
    /// </summary>
    public SeasonalTimeSeriesGeneratorBuilder<T> WithSeed(int seed)
    {
        var builder = Copy();
        builder._seed = seed;
        return builder;
    }

    /// <summary>
    /// Sets the seasonal cycle amplitude.
    /// </summary>
    public SeasonalTimeSeriesGeneratorBuilder<T> WithAmplitude(T amplitude)
    {
        var builder = Copy();
        builder._amplitude = amplitude;
        return builder;
    }

    /// <summary>
    /// Sets the number of generated timestamps in each cycle.
    /// </summary>
    public SeasonalTimeSeriesGeneratorBuilder<T> WithCycleLength(int cycleLength)
    {
        if (cycleLength <= 0)
            throw new ArgumentOutOfRangeException(nameof(cycleLength), "Cycle length must be positive.");

        var builder = Copy();
        builder._cycleLength = cycleLength;
        return builder;
    }

    /// <summary>
    /// Sets the value added to every generated seasonal point.
    /// </summary>
    public SeasonalTimeSeriesGeneratorBuilder<T> WithBaseline(T baseline)
    {
        var builder = Copy();
        builder._baseline = baseline;
        return builder;
    }

    /// <summary>
    /// Sets the maximum absolute optional noise added to each seasonal point.
    /// </summary>
    public SeasonalTimeSeriesGeneratorBuilder<T> WithNoiseAmplitude(T noiseAmplitude)
    {
        if (noiseAmplitude < T.Zero)
            throw new ArgumentOutOfRangeException(nameof(noiseAmplitude), "Noise amplitude must not be negative.");

        var builder = Copy();
        builder._noiseAmplitude = noiseAmplitude;
        return builder;
    }

    /// <summary>
    /// Selects the storage profile for a standard granularity.
    /// </summary>
    public SeasonalTimeSeriesGeneratorBuilder<T> WithProfile(TimeSeriesProfile profile)
    {
        var builder = Copy();
        builder._profile = profile;
        return builder;
    }

    private SeasonalTimeSeriesGeneratorBuilder<T> Copy() => (SeasonalTimeSeriesGeneratorBuilder<T>)MemberwiseClone();

    /// <summary>
    /// Materializes the configured Aion time series.
    /// </summary>
    public TimeSeries<T> Build()
    {
        return TimeSeriesGeneratorBuilderSupport.BuildSeries(
            _profile,
            _granularity,
            _start,
            _count,
            new SeasonalGeneratorStrategy<T>(_seed, _amplitude, _cycleLength, _baseline, _noiseAmplitude));
    }
}

/// <summary>
/// Configures deterministic sawtooth Aion time series generation.
/// </summary>
public sealed class SawtoothTimeSeriesGeneratorBuilder<T>
    : ITimeSeriesGenerator<T>
    where T : struct, INumber<T>
{
    private readonly Granularity _granularity;
    private DateTimeOffset _start;
    private int _count;
    private T _amplitude = T.One;
    private int _cycleLength = 1;
    private T _baseline;
    private TimeSeriesProfile _profile = TimeSeriesProfile.Performance;

    internal SawtoothTimeSeriesGeneratorBuilder(Granularity granularity)
    {
        _granularity = granularity;
    }

    /// <summary>
    /// Sets the first generated timestamp.
    /// </summary>
    public SawtoothTimeSeriesGeneratorBuilder<T> WithStart(DateTimeOffset start)
    {
        var builder = Copy();
        builder._start = start;
        return builder;
    }

    /// <summary>
    /// Sets the number of generated timestamps.
    /// </summary>
    public SawtoothTimeSeriesGeneratorBuilder<T> WithCount(int count)
    {
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count), "Count must not be negative.");

        var builder = Copy();
        builder._count = count;
        return builder;
    }

    /// <summary>
    /// Sets the ramp amplitude across each cycle.
    /// </summary>
    public SawtoothTimeSeriesGeneratorBuilder<T> WithAmplitude(T amplitude)
    {
        var builder = Copy();
        builder._amplitude = amplitude;
        return builder;
    }

    /// <summary>
    /// Sets the number of generated timestamps in each cycle.
    /// </summary>
    public SawtoothTimeSeriesGeneratorBuilder<T> WithCycleLength(int cycleLength)
    {
        if (cycleLength <= 0)
            throw new ArgumentOutOfRangeException(nameof(cycleLength), "Cycle length must be positive.");

        var builder = Copy();
        builder._cycleLength = cycleLength;
        return builder;
    }

    /// <summary>
    /// Sets the value added to every generated ramp point.
    /// </summary>
    public SawtoothTimeSeriesGeneratorBuilder<T> WithBaseline(T baseline)
    {
        var builder = Copy();
        builder._baseline = baseline;
        return builder;
    }

    /// <summary>
    /// Selects the storage profile for a standard granularity.
    /// </summary>
    public SawtoothTimeSeriesGeneratorBuilder<T> WithProfile(TimeSeriesProfile profile)
    {
        var builder = Copy();
        builder._profile = profile;
        return builder;
    }

    private SawtoothTimeSeriesGeneratorBuilder<T> Copy() => (SawtoothTimeSeriesGeneratorBuilder<T>)MemberwiseClone();

    /// <summary>
    /// Materializes the configured Aion time series.
    /// </summary>
    public TimeSeries<T> Build()
    {
        return TimeSeriesGeneratorBuilderSupport.BuildSeries(
            _profile,
            _granularity,
            _start,
            _count,
            new SawtoothGeneratorStrategy<T>(_amplitude, _cycleLength, _baseline));
    }
}

/// <summary>
/// Configures deterministic impulse Aion time series generation.
/// </summary>
public sealed class ImpulseTimeSeriesGeneratorBuilder<T>
    : ITimeSeriesGenerator<T>
    where T : struct, INumber<T>
{
    private readonly Granularity _granularity;
    private DateTimeOffset _start;
    private int _count;
    private T _baseline;
    private Dictionary<int, T> _spikes = [];
    private TimeSeriesProfile _profile = TimeSeriesProfile.Performance;

    internal ImpulseTimeSeriesGeneratorBuilder(Granularity granularity)
    {
        _granularity = granularity;
    }

    /// <summary>
    /// Sets the first generated timestamp.
    /// </summary>
    public ImpulseTimeSeriesGeneratorBuilder<T> WithStart(DateTimeOffset start)
    {
        var builder = Copy();
        builder._start = start;
        return builder;
    }

    /// <summary>
    /// Sets the number of generated timestamps.
    /// </summary>
    public ImpulseTimeSeriesGeneratorBuilder<T> WithCount(int count)
    {
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count), "Count must not be negative.");

        var builder = Copy();
        builder._count = count;
        return builder;
    }

    /// <summary>
    /// Sets the value emitted when no spike exists at a generated point index.
    /// </summary>
    public ImpulseTimeSeriesGeneratorBuilder<T> WithBaseline(T baseline)
    {
        var builder = Copy();
        builder._baseline = baseline;
        return builder;
    }

    /// <summary>
    /// Sets spike values at generated point indexes.
    /// </summary>
    public ImpulseTimeSeriesGeneratorBuilder<T> WithSpikes(params (int Index, T Value)[] spikes)
    {
        ArgumentNullException.ThrowIfNull(spikes);
        if (spikes.Any(spike => spike.Index < 0))
            throw new ArgumentOutOfRangeException(nameof(spikes), "Spike indexes must not be negative.");

        var builder = Copy();
        builder._spikes = spikes.ToDictionary(spike => spike.Index, spike => spike.Value);
        return builder;
    }

    /// <summary>
    /// Selects the storage profile for a standard granularity.
    /// </summary>
    public ImpulseTimeSeriesGeneratorBuilder<T> WithProfile(TimeSeriesProfile profile)
    {
        var builder = Copy();
        builder._profile = profile;
        return builder;
    }

    private ImpulseTimeSeriesGeneratorBuilder<T> Copy() => (ImpulseTimeSeriesGeneratorBuilder<T>)MemberwiseClone();

    /// <summary>
    /// Materializes the configured Aion time series.
    /// </summary>
    public TimeSeries<T> Build()
    {
        return TimeSeriesGeneratorBuilderSupport.BuildSeries(
            _profile,
            _granularity,
            _start,
            _count,
            new ImpulseGeneratorStrategy<T>(_baseline, _spikes));
    }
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

/// <summary>
/// Configures deterministic composite Aion time series generation.
/// </summary>
public sealed class CompositeTimeSeriesGeneratorBuilder<T> : ITimeSeriesGenerator<T>
    where T : struct, INumber<T>
{
    private readonly ITimeSeriesGenerator<T> _left;
    private readonly ITimeSeriesGenerator<T> _right;
    private readonly Func<T, T, T> _combine;

    internal CompositeTimeSeriesGeneratorBuilder(
        ITimeSeriesGenerator<T> left,
        ITimeSeriesGenerator<T> right,
        Func<T, T, T> combine)
    {
        _left = left ?? throw new ArgumentNullException(nameof(left));
        _right = right ?? throw new ArgumentNullException(nameof(right));
        _combine = combine ?? throw new ArgumentNullException(nameof(combine));
    }

    /// <summary>
    /// Materializes the configured composite Aion time series.
    /// </summary>
    public TimeSeries<T> Build() => GenerationComposition.Combine(_left.Build(), _right.Build(), _combine);
}

internal static class TimeSeriesGeneratorBuilderSupport
{
    public static TimeSeries<T> BuildSeries<T>(
        TimeSeriesProfile profile,
        Granularity granularity,
        DateTimeOffset start,
        int count,
        IGeneratorStrategy<T> strategy)
        where T : struct, INumber<T>
    {
        var series = TimeSeries<T>.Create(granularity, profile, count);
        GenerationGrid.FillCount(series, start, count, strategy);
        return series;
    }
}
