using System.Numerics;

namespace Aion.Testing;

/// <summary>
/// Starts deterministic Aion time-series data generators.
/// </summary>
public static class TimeSeriesGenerator
{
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
    /// Combines aligned points from two generators, retaining the left profile.
    /// </summary>
    public static CompositeTimeSeriesGeneratorBuilder<T> Composite<T>(
        ITimeSeriesGenerator<T> left,
        ITimeSeriesGenerator<T> right,
        Func<T, T, T> combine)
        where T : struct, INumber<T> =>
        new(left, right, combine);
}

/// <summary>
/// Materializes deterministic Aion time series.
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
        _start = start;
        return this;
    }

    /// <summary>
    /// Sets the number of generated timestamps.
    /// </summary>
    public ConstantTimeSeriesGeneratorBuilder<T> WithCount(int count)
    {
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count), "Count must not be negative.");

        _count = count;
        return this;
    }

    /// <summary>
    /// Sets the value emitted at every generated timestamp.
    /// </summary>
    public ConstantTimeSeriesGeneratorBuilder<T> WithValue(T value)
    {
        _value = value;
        return this;
    }

    /// <summary>
    /// Selects the storage profile for a standard granularity.
    /// </summary>
    public ConstantTimeSeriesGeneratorBuilder<T> WithProfile(TimeSeriesProfile profile)
    {
        _profile = profile;
        return this;
    }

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
        _start = start;
        return this;
    }

    /// <summary>
    /// Sets the number of generated timestamps.
    /// </summary>
    public RandomWalkTimeSeriesGeneratorBuilder<T> WithCount(int count)
    {
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count), "Count must not be negative.");

        _count = count;
        return this;
    }

    /// <summary>
    /// Sets the deterministic seed used for random walk steps.
    /// </summary>
    public RandomWalkTimeSeriesGeneratorBuilder<T> WithSeed(int seed)
    {
        _seed = seed;
        return this;
    }

    /// <summary>
    /// Sets the first random-walk value.
    /// </summary>
    public RandomWalkTimeSeriesGeneratorBuilder<T> WithInitialValue(T initialValue)
    {
        _initialValue = initialValue;
        return this;
    }

    /// <summary>
    /// Sets the maximum absolute size of each generated step.
    /// </summary>
    public RandomWalkTimeSeriesGeneratorBuilder<T> WithVolatility(T volatility)
    {
        if (volatility < T.Zero)
            throw new ArgumentOutOfRangeException(nameof(volatility), "Volatility must not be negative.");

        _volatility = volatility;
        return this;
    }

    /// <summary>
    /// Selects the storage profile for a standard granularity.
    /// </summary>
    public RandomWalkTimeSeriesGeneratorBuilder<T> WithProfile(TimeSeriesProfile profile)
    {
        _profile = profile;
        return this;
    }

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
        _start = start;
        return this;
    }

    /// <summary>
    /// Sets the number of generated timestamps.
    /// </summary>
    public LinearTrendTimeSeriesGeneratorBuilder<T> WithCount(int count)
    {
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count), "Count must not be negative.");

        _count = count;
        return this;
    }

    /// <summary>
    /// Sets the first trend value.
    /// </summary>
    public LinearTrendTimeSeriesGeneratorBuilder<T> WithInitialValue(T initialValue)
    {
        _initialValue = initialValue;
        return this;
    }

    /// <summary>
    /// Sets the value added at each generated timestamp.
    /// </summary>
    public LinearTrendTimeSeriesGeneratorBuilder<T> WithStep(T step)
    {
        _step = step;
        return this;
    }

    /// <summary>
    /// Selects the storage profile for a standard granularity.
    /// </summary>
    public LinearTrendTimeSeriesGeneratorBuilder<T> WithProfile(TimeSeriesProfile profile)
    {
        _profile = profile;
        return this;
    }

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
        _start = start;
        return this;
    }

    /// <summary>
    /// Sets the number of generated timestamps.
    /// </summary>
    public StepFunctionTimeSeriesGeneratorBuilder<T> WithCount(int count)
    {
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count), "Count must not be negative.");

        _count = count;
        return this;
    }

    /// <summary>
    /// Sets the step levels used in order.
    /// </summary>
    public StepFunctionTimeSeriesGeneratorBuilder<T> WithValues(params T[] values)
    {
        if (values.Length == 0)
            throw new ArgumentException("At least one step value is required.", nameof(values));

        _values = values.ToArray();
        return this;
    }

    /// <summary>
    /// Sets how many generated timestamps each level lasts.
    /// </summary>
    public StepFunctionTimeSeriesGeneratorBuilder<T> WithStepLength(int stepLength)
    {
        if (stepLength <= 0)
            throw new ArgumentOutOfRangeException(nameof(stepLength), "Step length must be positive.");

        _stepLength = stepLength;
        return this;
    }

    /// <summary>
    /// Selects the storage profile for a standard granularity.
    /// </summary>
    public StepFunctionTimeSeriesGeneratorBuilder<T> WithProfile(TimeSeriesProfile profile)
    {
        _profile = profile;
        return this;
    }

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
        _start = start;
        return this;
    }

    /// <summary>
    /// Sets the number of generated timestamps.
    /// </summary>
    public SeasonalTimeSeriesGeneratorBuilder<T> WithCount(int count)
    {
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count), "Count must not be negative.");

        _count = count;
        return this;
    }

    /// <summary>
    /// Sets the deterministic seed used for optional seasonal noise.
    /// </summary>
    public SeasonalTimeSeriesGeneratorBuilder<T> WithSeed(int seed)
    {
        _seed = seed;
        return this;
    }

    /// <summary>
    /// Sets the seasonal cycle amplitude.
    /// </summary>
    public SeasonalTimeSeriesGeneratorBuilder<T> WithAmplitude(T amplitude)
    {
        _amplitude = amplitude;
        return this;
    }

    /// <summary>
    /// Sets the number of generated timestamps in each cycle.
    /// </summary>
    public SeasonalTimeSeriesGeneratorBuilder<T> WithCycleLength(int cycleLength)
    {
        if (cycleLength <= 0)
            throw new ArgumentOutOfRangeException(nameof(cycleLength), "Cycle length must be positive.");

        _cycleLength = cycleLength;
        return this;
    }

    /// <summary>
    /// Sets the value added to every generated seasonal point.
    /// </summary>
    public SeasonalTimeSeriesGeneratorBuilder<T> WithBaseline(T baseline)
    {
        _baseline = baseline;
        return this;
    }

    /// <summary>
    /// Sets the maximum absolute optional noise added to each seasonal point.
    /// </summary>
    public SeasonalTimeSeriesGeneratorBuilder<T> WithNoiseAmplitude(T noiseAmplitude)
    {
        if (noiseAmplitude < T.Zero)
            throw new ArgumentOutOfRangeException(nameof(noiseAmplitude), "Noise amplitude must not be negative.");

        _noiseAmplitude = noiseAmplitude;
        return this;
    }

    /// <summary>
    /// Selects the storage profile for a standard granularity.
    /// </summary>
    public SeasonalTimeSeriesGeneratorBuilder<T> WithProfile(TimeSeriesProfile profile)
    {
        _profile = profile;
        return this;
    }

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
        _start = start;
        return this;
    }

    /// <summary>
    /// Sets the number of generated timestamps.
    /// </summary>
    public SawtoothTimeSeriesGeneratorBuilder<T> WithCount(int count)
    {
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count), "Count must not be negative.");

        _count = count;
        return this;
    }

    /// <summary>
    /// Sets the ramp amplitude across each cycle.
    /// </summary>
    public SawtoothTimeSeriesGeneratorBuilder<T> WithAmplitude(T amplitude)
    {
        _amplitude = amplitude;
        return this;
    }

    /// <summary>
    /// Sets the number of generated timestamps in each cycle.
    /// </summary>
    public SawtoothTimeSeriesGeneratorBuilder<T> WithCycleLength(int cycleLength)
    {
        if (cycleLength <= 0)
            throw new ArgumentOutOfRangeException(nameof(cycleLength), "Cycle length must be positive.");

        _cycleLength = cycleLength;
        return this;
    }

    /// <summary>
    /// Sets the value added to every generated ramp point.
    /// </summary>
    public SawtoothTimeSeriesGeneratorBuilder<T> WithBaseline(T baseline)
    {
        _baseline = baseline;
        return this;
    }

    /// <summary>
    /// Selects the storage profile for a standard granularity.
    /// </summary>
    public SawtoothTimeSeriesGeneratorBuilder<T> WithProfile(TimeSeriesProfile profile)
    {
        _profile = profile;
        return this;
    }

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
        _start = start;
        return this;
    }

    /// <summary>
    /// Sets the number of generated timestamps.
    /// </summary>
    public ImpulseTimeSeriesGeneratorBuilder<T> WithCount(int count)
    {
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count), "Count must not be negative.");

        _count = count;
        return this;
    }

    /// <summary>
    /// Sets the value emitted when no spike exists at a generated point index.
    /// </summary>
    public ImpulseTimeSeriesGeneratorBuilder<T> WithBaseline(T baseline)
    {
        _baseline = baseline;
        return this;
    }

    /// <summary>
    /// Sets spike values at generated point indexes.
    /// </summary>
    public ImpulseTimeSeriesGeneratorBuilder<T> WithSpikes(params (int Index, T Value)[] spikes)
    {
        if (spikes.Any(spike => spike.Index < 0))
            throw new ArgumentOutOfRangeException(nameof(spikes), "Spike indexes must not be negative.");

        _spikes = spikes.ToDictionary(spike => spike.Index, spike => spike.Value);
        return this;
    }

    /// <summary>
    /// Selects the storage profile for a standard granularity.
    /// </summary>
    public ImpulseTimeSeriesGeneratorBuilder<T> WithProfile(TimeSeriesProfile profile)
    {
        _profile = profile;
        return this;
    }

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
    private double _gapProbability;

    internal SparseTimeSeriesGeneratorBuilder(ITimeSeriesGenerator<T> source)
    {
        _source = source;
    }

    /// <summary>
    /// Sets the deterministic seed used for gap decisions.
    /// </summary>
    public SparseTimeSeriesGeneratorBuilder<T> WithSeed(int seed)
    {
        _seed = seed;
        return this;
    }

    /// <summary>
    /// Sets the probability that each explicit point will be removed.
    /// </summary>
    public SparseTimeSeriesGeneratorBuilder<T> WithGapProbability(double gapProbability)
    {
        if (gapProbability is < 0.0 or > 1.0)
            throw new ArgumentOutOfRangeException(nameof(gapProbability), "Gap probability must be between 0 and 1.");

        _gapProbability = gapProbability;
        return this;
    }

    /// <summary>
    /// Materializes the configured sparse-with-gaps Aion series.
    /// </summary>
    public TimeSeries<T> Build()
    {
        var series = _source.Build();
        var random = new Random(_seed);

        foreach (var point in series.GetPoints().ToArray())
        {
            if (random.NextDouble() < _gapProbability)
                series.Remove(point.Timestamp);
        }

        return series;
    }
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
    public TimeSeries<T> Build()
    {
        var left = _left.Build();
        var right = _right.Build();

        if (left.Granularity != right.Granularity)
            throw new InvalidOperationException("Composite generators must use the same granularity.");

        var series = TimeSeries<T>.Create(left.Granularity, left.Profile, left.Count);

        foreach (var point in left.GetPoints())
        {
            if (right.TryGetValue(point.Timestamp, out var rightValue))
                series[point.Timestamp] = _combine(point.Value, rightValue);
        }

        return series;
    }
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
        for (var i = 0; i < count; i++)
            series[AddPeriod(start, granularity, i)] = strategy.GetValue(i);

        return series;
    }

    private static DateTimeOffset AddPeriod(DateTimeOffset timestamp, Granularity granularity, int count) =>
        granularity switch
        {
            Granularity.FiveMinutes => timestamp.AddMinutes(5 * count),
            Granularity.QuaterHour => timestamp.AddMinutes(15 * count),
            Granularity.HalfHour => timestamp.AddMinutes(30 * count),
            Granularity.Hour => timestamp.AddHours(count),
            Granularity.HalfDay => timestamp.AddHours(12 * count),
            Granularity.Day => timestamp.AddDays(count),
            Granularity.Week => timestamp.AddDays(7 * count),
            Granularity.Month => timestamp.AddMonths(count),
            Granularity.QuaterYear => timestamp.AddMonths(3 * count),
            Granularity.HalfYear => timestamp.AddMonths(6 * count),
            Granularity.Year => timestamp.AddYears(count),
            Granularity.NonStandard => timestamp.AddDays(count),
            _ => throw new NotSupportedException($"Granularity {granularity} is not supported by deterministic generators."),
        };
}
