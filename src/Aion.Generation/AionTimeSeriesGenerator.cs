using System.Numerics;

namespace Aion.Generation;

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
/// Configures and materializes deterministic Aion time-series instances. Configuration methods return new builders.
/// </summary>
/// <typeparam name="T">The numeric value type stored in the generated series.</typeparam>
public sealed class AionTimeSeriesGeneratorBuilder<T>
    : ITimeSeriesGenerator<T>
    where T : struct, INumber<T>
{
    private Granularity _granularity = Granularity.Hour;
    private int? _count;
    private DateTimeOffset? _start;
    private (DateOnly First, DateOnly Next)? _window;
    private DateTimeOffset[]? _instants;
    private TimeZoneInfo? _timeZone;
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
    private GenerationGaps _gaps;

    /// <summary>
    /// Sets the granularity used for generated timestamps.
    /// </summary>
    public AionTimeSeriesGeneratorBuilder<T> WithGranularity(Granularity granularity)
    {
        if (granularity != Granularity.NonStandard && _instants is not null)
            throw new InvalidOperationException("Exact instants require irregular generation.");

        var builder = Copy();
        builder._granularity = granularity;
        return builder;
    }

    /// <summary>
    /// Sets the number of generated points.
    /// </summary>
    public AionTimeSeriesGeneratorBuilder<T> WithCount(int count)
    {
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count), "Count must not be negative.");
        RejectExplicitSchedule();

        var builder = Copy();
        builder._count = count;
        return builder;
    }

    /// <summary>
    /// Sets the first generated timestamp.
    /// </summary>
    public AionTimeSeriesGeneratorBuilder<T> StartingAt(DateTimeOffset start)
    {
        RejectExplicitSchedule();
        var builder = Copy();
        builder._start = start;
        return builder;
    }

    /// <summary>
    /// Sets the first generated timestamp.
    /// </summary>
    public AionTimeSeriesGeneratorBuilder<T> WithStart(DateTimeOffset start) => StartingAt(start);

    /// <summary>Uses exact, strictly increasing observation instants in place of a start, count or local window.</summary>
    public AionTimeSeriesGeneratorBuilder<T> WithInstants(params DateTimeOffset[] instants)
    {
        ArgumentNullException.ThrowIfNull(instants);
        if (_start.HasValue || _count.HasValue || _window.HasValue)
            throw new InvalidOperationException("Exact instants cannot be combined with a start, count or local window.");

        var copy = instants.ToArray();
        for (var i = 1; i < copy.Length; i++)
            if (copy[i] <= copy[i - 1])
                throw new ArgumentException("Exact instants must be strictly increasing.", nameof(instants));

        var builder = Copy();
        builder._granularity = Granularity.NonStandard;
        builder._instants = copy;
        return builder;
    }

    /// <summary>Selects the time zone for calendar boundaries and timestamp offsets. Null uses UTC.</summary>
    public AionTimeSeriesGeneratorBuilder<T> WithTimeZone(TimeZoneInfo? timeZone)
    {
        var builder = Copy();
        builder._timeZone = timeZone;
        return builder;
    }

    /// <summary>Generates every grid slot in the selected local day, excluding the next day's start.</summary>
    public AionTimeSeriesGeneratorBuilder<T> DuringLocalDay(DateOnly day) => During(day, day.AddDays(1));

    /// <summary>Generates every grid slot in the selected local month, excluding the next month's start.</summary>
    public AionTimeSeriesGeneratorBuilder<T> DuringLocalMonth(int year, int month)
    {
        var first = new DateOnly(year, month, 1);
        return During(first, first.AddMonths(1));
    }

    /// <summary>Generates every grid slot in the selected local year, excluding the next year's start.</summary>
    public AionTimeSeriesGeneratorBuilder<T> DuringLocalYear(int year)
    {
        var first = new DateOnly(year, 1, 1);
        return During(first, first.AddYears(1));
    }

    /// <summary>
    /// Sets the deterministic seed used to generate values.
    /// </summary>
    public AionTimeSeriesGeneratorBuilder<T> WithSeed(int seed)
    {
        var builder = Copy();
        builder._seed = seed;
        return builder;
    }

    /// <summary>
    /// Selects the storage profile for a standard granularity.
    /// </summary>
    public AionTimeSeriesGeneratorBuilder<T> WithProfile(TimeSeriesProfile profile)
    {
        var builder = Copy();
        builder._profile = profile;
        return builder;
    }

    /// <summary>Selects the default seeded random pattern (values from one through nine).</summary>
    public AionTimeSeriesGeneratorBuilder<T> SeededRandom()
    {
        var builder = Copy();
        builder._kind = AionGeneratorKind.SeededRandom;
        return builder;
    }

    /// <summary>
    /// Selects constant value generation.
    /// </summary>
    public AionTimeSeriesGeneratorBuilder<T> Constant(T value)
    {
        var builder = Copy();
        builder._kind = AionGeneratorKind.Constant;
        builder._constantValue = value;
        return builder;
    }

    /// <summary>
    /// Selects deterministic random-walk generation.
    /// </summary>
    public AionTimeSeriesGeneratorBuilder<T> RandomWalk(T initialValue, T volatility)
    {
        if (volatility < T.Zero)
            throw new ArgumentOutOfRangeException(nameof(volatility), "Volatility must not be negative.");

        var builder = Copy();
        builder._kind = AionGeneratorKind.RandomWalk;
        builder._initialValue = initialValue;
        builder._volatility = volatility;
        return builder;
    }

    /// <summary>
    /// Selects linear-trend generation.
    /// </summary>
    public AionTimeSeriesGeneratorBuilder<T> LinearTrend(T initialValue, T step)
    {
        var builder = Copy();
        builder._kind = AionGeneratorKind.LinearTrend;
        builder._initialValue = initialValue;
        builder._step = step;
        return builder;
    }

    /// <summary>
    /// Selects step-function generation.
    /// </summary>
    public AionTimeSeriesGeneratorBuilder<T> StepFunction(int stepLength, params T[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (stepLength <= 0)
            throw new ArgumentOutOfRangeException(nameof(stepLength), "Step length must be positive.");

        if (values.Length == 0)
            throw new ArgumentException("At least one step value is required.", nameof(values));

        var builder = Copy();
        builder._kind = AionGeneratorKind.StepFunction;
        builder._stepLength = stepLength;
        builder._stepValues = values.ToArray();
        return builder;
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

        var builder = Copy();
        builder._kind = AionGeneratorKind.Seasonal;
        builder._amplitude = amplitude;
        builder._cycleLength = cycleLength;
        builder._baseline = baseline;
        builder._noiseAmplitude = noiseAmplitude;
        return builder;
    }

    /// <summary>
    /// Selects repeating sawtooth ramp generation.
    /// </summary>
    public AionTimeSeriesGeneratorBuilder<T> Sawtooth(T amplitude, int cycleLength, T baseline = default)
    {
        if (cycleLength <= 0)
            throw new ArgumentOutOfRangeException(nameof(cycleLength), "Cycle length must be positive.");

        var builder = Copy();
        builder._kind = AionGeneratorKind.Sawtooth;
        builder._amplitude = amplitude;
        builder._cycleLength = cycleLength;
        builder._baseline = baseline;
        return builder;
    }

    /// <summary>
    /// Selects baseline generation with configured impulse spikes at generated point indexes.
    /// </summary>
    public AionTimeSeriesGeneratorBuilder<T> Impulse(T baseline, params (int Index, T Value)[] spikes)
    {
        ArgumentNullException.ThrowIfNull(spikes);
        if (spikes.Any(spike => spike.Index < 0))
            throw new ArgumentOutOfRangeException(nameof(spikes), "Spike indexes must not be negative.");

        var builder = Copy();
        builder._kind = AionGeneratorKind.Impulse;
        builder._baseline = baseline;
        builder._spikes = spikes.ToDictionary(spike => spike.Index, spike => spike.Value);
        return builder;
    }

    /// <summary>
    /// Removes explicit points from the selected generator with the configured probability.
    /// </summary>
    public AionTimeSeriesGeneratorBuilder<T> Sparse(double gapProbability)
    {
        var builder = Copy();
        builder._gaps = _gaps.WithProbability(gapProbability);
        return builder;
    }

    /// <summary>Omits observations in the half-open interval, without shifting the remaining timestamps.</summary>
    public AionTimeSeriesGeneratorBuilder<T> WithGap(DateTimeOffset startInclusive, DateTimeOffset endExclusive)
    {
        var builder = Copy();
        builder._gaps = _gaps.WithGap(startInclusive, endExclusive);
        return builder;
    }

    /// <summary>
    /// Materializes a deterministic Aion time series from the configured values.
    /// </summary>
    public TimeSeries<T> Build() => Build((granularity, profile, count) =>
        TimeSeries<T>.Create(granularity, profile, count, _timeZone));

    internal TimeSeries<T> Build(Func<Granularity, TimeSeriesProfile, int, TimeSeries<T>> create)
    {
        var count = _instants?.Length ?? _count ?? 0;
        var series = create(_granularity, _profile, count);
        var strategy = CreateStrategy();
        if (_instants is { } instants)
        {
            for (var i = 0; i < instants.Length; i++)
                series[instants[i]] = strategy.GetValue(i);
        }
        else if (_window is { } window)
            GenerationGrid.FillWindow(series, window.First, window.Next, strategy);
        else
            GenerationGrid.FillCount(series, _start ?? default, count, strategy);
        _gaps.Apply(series, _seed);

        return series;
    }

    private AionTimeSeriesGeneratorBuilder<T> Copy() => (AionTimeSeriesGeneratorBuilder<T>)MemberwiseClone();

    private AionTimeSeriesGeneratorBuilder<T> During(DateOnly first, DateOnly next)
    {
        if (_start.HasValue || _count.HasValue || _instants is not null)
            throw new InvalidOperationException("A local window cannot be combined with a start, count or exact instants.");

        var builder = Copy();
        builder._window = (first, next);
        return builder;
    }

    private void RejectExplicitSchedule()
    {
        if (_window.HasValue || _instants is not null)
            throw new InvalidOperationException("A start or count cannot be combined with a local window or exact instants.");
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
