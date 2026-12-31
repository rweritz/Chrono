using System.Numerics;
using Aion.Generation;
using NodaTime;
using static Aion.NodaTime.InstantConversion;

namespace Aion.NodaTime.Generation;

/// <summary>Starts deterministic time-series generators that use NodaTime instants and zone rules.</summary>
public static class NodaTimeSeriesGenerator
{
    /// <summary>Starts a reusable generator for any pattern, with an hourly UTC grid by default.</summary>
    public static NodaTimeSeriesGeneratorBuilder<T> For<T>(Granularity granularity = Granularity.Hour)
        where T : struct, INumber<T> => new(TimeSeriesGenerator.For<T>(granularity));

    /// <summary>Starts a generator that emits deterministic seeded random values.</summary>
    public static NodaTimeSeriesGeneratorBuilder<T> SeededRandom<T>(Granularity granularity = Granularity.Hour)
        where T : struct, INumber<T> => For<T>(granularity);

    /// <summary>Starts a generator that emits the same value at every configured instant.</summary>
    public static NodaTimeSeriesGeneratorBuilder<T> Constant<T>(Granularity granularity, T value)
        where T : struct, INumber<T> => For<T>(granularity).Constant(value);

    /// <summary>Starts a generator that emits a deterministic random walk.</summary>
    public static NodaTimeSeriesGeneratorBuilder<T> RandomWalk<T>(Granularity granularity, T initialValue, T volatility)
        where T : struct, INumber<T> => For<T>(granularity).RandomWalk(initialValue, volatility);

    /// <summary>Starts a generator that emits an arithmetic sequence.</summary>
    public static NodaTimeSeriesGeneratorBuilder<T> LinearTrend<T>(Granularity granularity, T initialValue, T step)
        where T : struct, INumber<T> => For<T>(granularity).LinearTrend(initialValue, step);

    /// <summary>Starts a generator that emits levels in fixed-length steps on a sampled grid.</summary>
    public static NodaTimeSeriesGeneratorBuilder<T> StepFunction<T>(Granularity granularity, int stepLength, params T[] values)
        where T : struct, INumber<T> => For<T>(granularity).StepFunction(stepLength, values);

    /// <summary>Starts a generator that emits a sinusoidal seasonal cycle, with optional seeded noise.</summary>
    public static NodaTimeSeriesGeneratorBuilder<T> Seasonal<T>(Granularity granularity, T amplitude, int cycleLength,
        T baseline = default, T noiseAmplitude = default)
        where T : struct, INumber<T> => For<T>(granularity).Seasonal(amplitude, cycleLength, baseline, noiseAmplitude);

    /// <summary>Starts a generator that emits a repeating sawtooth ramp.</summary>
    public static NodaTimeSeriesGeneratorBuilder<T> Sawtooth<T>(Granularity granularity, T amplitude, int cycleLength,
        T baseline = default)
        where T : struct, INumber<T> => For<T>(granularity).Sawtooth(amplitude, cycleLength, baseline);

    /// <summary>Starts a generator that emits a baseline with configured impulses at sample indexes.</summary>
    public static NodaTimeSeriesGeneratorBuilder<T> Impulse<T>(Granularity granularity, T baseline, params (int Index, T Value)[] spikes)
        where T : struct, INumber<T> => For<T>(granularity).Impulse(baseline, spikes);

    /// <summary>Starts a generator on exact, strictly increasing instants without grid alignment.</summary>
    public static NodaTimeSeriesGeneratorBuilder<T> Irregular<T>(params Instant[] instants)
        where T : struct, INumber<T> => For<T>().WithInstants(instants);

    /// <summary>
    /// Starts an unbroken regular series at the initial value, applying aligned changes after the start and
    /// through the inclusive end. This is separate from the sampled <see cref="StepFunction{T}"/> pattern.
    /// </summary>
    public static BoundedStepwiseNodaTimeSeriesGeneratorBuilder<T> BoundedStepwise<T>(Granularity granularity,
        Instant startInclusive, Instant endInclusive, T initialValue, params (Instant Timestamp, T Value)[] changes)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(changes);
        return new(TimeSeriesGenerator.BoundedStepwise(granularity,
            ToNative(startInclusive), ToNative(endInclusive), initialValue,
            changes.Select(change => (ToNative(change.Timestamp), change.Value)).ToArray()));
    }

    /// <summary>Starts a generator that omits observations from another generator.</summary>
    public static SparseNodaTimeSeriesGeneratorBuilder<T> Sparse<T>(INodaTimeSeriesGenerator<T> source)
        where T : struct, INumber<T> => new(source);

    /// <summary>Combines observations at shared instants, retaining the left profile and zone rules.</summary>
    public static INodaTimeSeriesGenerator<T> Composite<T>(INodaTimeSeriesGenerator<T> left,
        INodaTimeSeriesGenerator<T> right, Func<T, T, T> combine)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        ArgumentNullException.ThrowIfNull(combine);
        return new CompositeGenerator<T>(left, right, combine);
    }

    private sealed class CompositeGenerator<T>(INodaTimeSeriesGenerator<T> left, INodaTimeSeriesGenerator<T> right,
        Func<T, T, T> combine) : INodaTimeSeriesGenerator<T> where T : struct, INumber<T>
    {
        public NodaTimeSeries<T> Build() => new(GenerationComposition.Combine(left.Build().Source, right.Build().Source, combine));
    }
}

/// <summary>Materializes deterministic NodaTime series. Each build returns a new series.</summary>
public interface INodaTimeSeriesGenerator<T> where T : struct, INumber<T>
{
    /// <summary>Materializes the configured NodaTime series.</summary>
    NodaTimeSeries<T> Build();
}

/// <summary>Configures deterministic NodaTime series. Configuration methods return new builders.</summary>
public sealed class NodaTimeSeriesGeneratorBuilder<T> : INodaTimeSeriesGenerator<T> where T : struct, INumber<T>
{
    private readonly AionTimeSeriesGeneratorBuilder<T> _configuration;
    private readonly DateTimeZone? _timeZone;

    internal NodaTimeSeriesGeneratorBuilder(AionTimeSeriesGeneratorBuilder<T> configuration, DateTimeZone? timeZone = null)
    {
        _configuration = configuration;
        _timeZone = timeZone;
    }

    /// <summary>Selects the granularity of the sampled grid.</summary>
    public NodaTimeSeriesGeneratorBuilder<T> WithGranularity(Granularity granularity) =>
        With(_configuration.WithGranularity(granularity));

    /// <summary>Selects the number of samples, instead of a local window or a list of exact instants.</summary>
    public NodaTimeSeriesGeneratorBuilder<T> WithCount(int count) => With(_configuration.WithCount(count));

    /// <summary>Selects the first sample instant, which must have exact tick precision.</summary>
    public NodaTimeSeriesGeneratorBuilder<T> WithStart(Instant start) => With(_configuration.WithStart(ToNative(start)));

    /// <summary>Selects the first sample instant, which must have exact tick precision.</summary>
    public NodaTimeSeriesGeneratorBuilder<T> StartingAt(Instant start) => WithStart(start);

    /// <summary>Uses exact, strictly increasing instants instead of a sampled grid. Inputs must have tick precision.</summary>
    public NodaTimeSeriesGeneratorBuilder<T> WithInstants(params Instant[] instants)
    {
        ArgumentNullException.ThrowIfNull(instants);
        return With(_configuration.WithInstants(instants.Select(ToNative).ToArray()));
    }

    /// <summary>Selects the actual zone used for local windows, calendar grids and zoned timestamps. Null uses UTC.</summary>
    public NodaTimeSeriesGeneratorBuilder<T> WithTimeZone(DateTimeZone? timeZone) => new(_configuration, timeZone);

    /// <summary>Generates every grid slot in the selected local day, excluding the next day's start.</summary>
    public NodaTimeSeriesGeneratorBuilder<T> DuringLocalDay(LocalDate day)
    {
        var iso = day.WithCalendar(CalendarSystem.Iso);
        return With(_configuration.DuringLocalDay(new DateOnly(iso.Year, iso.Month, iso.Day)));
    }

    /// <summary>Generates every slot in the selected ISO local month, excluding the next month's start.</summary>
    public NodaTimeSeriesGeneratorBuilder<T> DuringLocalMonth(int year, int month) =>
        With(_configuration.DuringLocalMonth(year, month));

    /// <summary>Generates every slot in the selected ISO local year, excluding the next year's start.</summary>
    public NodaTimeSeriesGeneratorBuilder<T> DuringLocalYear(int year) =>
        With(_configuration.DuringLocalYear(year));

    /// <summary>Selects the seed, reset at the start of every build.</summary>
    public NodaTimeSeriesGeneratorBuilder<T> WithSeed(int seed) => With(_configuration.WithSeed(seed));

    /// <summary>Selects the storage profile for a regular series.</summary>
    public NodaTimeSeriesGeneratorBuilder<T> WithProfile(TimeSeriesProfile profile) => With(_configuration.WithProfile(profile));

    /// <summary>Selects the default seeded random pattern (values from one through nine).</summary>
    public NodaTimeSeriesGeneratorBuilder<T> SeededRandom() => With(_configuration.SeededRandom());

    /// <summary>Selects constant value generation.</summary>
    public NodaTimeSeriesGeneratorBuilder<T> Constant(T value) => With(_configuration.Constant(value));

    /// <summary>Selects deterministic random-walk generation.</summary>
    public NodaTimeSeriesGeneratorBuilder<T> RandomWalk(T initialValue, T volatility) =>
        With(_configuration.RandomWalk(initialValue, volatility));

    /// <summary>Selects linear-trend generation.</summary>
    public NodaTimeSeriesGeneratorBuilder<T> LinearTrend(T initialValue, T step) =>
        With(_configuration.LinearTrend(initialValue, step));

    /// <summary>Selects sampled step-function generation and snapshots the supplied levels.</summary>
    public NodaTimeSeriesGeneratorBuilder<T> StepFunction(int stepLength, params T[] values) =>
        With(_configuration.StepFunction(stepLength, values));

    /// <summary>Selects sinusoidal seasonal generation, with optional seeded noise.</summary>
    public NodaTimeSeriesGeneratorBuilder<T> Seasonal(T amplitude, int cycleLength, T baseline = default, T noiseAmplitude = default) =>
        With(_configuration.Seasonal(amplitude, cycleLength, baseline, noiseAmplitude));

    /// <summary>Selects repeating sawtooth ramp generation.</summary>
    public NodaTimeSeriesGeneratorBuilder<T> Sawtooth(T amplitude, int cycleLength, T baseline = default) =>
        With(_configuration.Sawtooth(amplitude, cycleLength, baseline));

    /// <summary>Selects a baseline and snapshots impulse spikes at sample indexes.</summary>
    public NodaTimeSeriesGeneratorBuilder<T> Impulse(T baseline, params (int Index, T Value)[] spikes) =>
        With(_configuration.Impulse(baseline, spikes));

    /// <summary>Selects the seeded probability that an observation will be omitted.</summary>
    public NodaTimeSeriesGeneratorBuilder<T> Sparse(double gapProbability) => With(_configuration.Sparse(gapProbability));

    /// <summary>Omits observations in the half-open interval, without shifting the remaining instants.</summary>
    public NodaTimeSeriesGeneratorBuilder<T> WithGap(Instant startInclusive, Instant endExclusive) =>
        With(_configuration.WithGap(ToNative(startInclusive), ToNative(endExclusive)));

    /// <summary>Returns a new series, retaining the selected NodaTime zone and exact instants.</summary>
    public NodaTimeSeries<T> Build() => new(_configuration.Build((granularity, profile, count) =>
        NodaTimeSeries<T>.Create(granularity, profile, count, _timeZone).Source));

    private NodaTimeSeriesGeneratorBuilder<T> With(AionTimeSeriesGeneratorBuilder<T> configuration) =>
        new(configuration, _timeZone);
}

/// <summary>Configures an unbroken regular grid with an initial value, optional changes and inclusive bounds.</summary>
public sealed class BoundedStepwiseNodaTimeSeriesGeneratorBuilder<T> : INodaTimeSeriesGenerator<T>
    where T : struct, INumber<T>
{
    private readonly BoundedStepwiseTimeSeriesGeneratorBuilder<T> _configuration;
    private readonly DateTimeZone? _timeZone;

    internal BoundedStepwiseNodaTimeSeriesGeneratorBuilder(BoundedStepwiseTimeSeriesGeneratorBuilder<T> configuration,
        DateTimeZone? timeZone = null)
    {
        _configuration = configuration;
        _timeZone = timeZone;
    }

    /// <summary>Returns a builder with the selected storage profile.</summary>
    public BoundedStepwiseNodaTimeSeriesGeneratorBuilder<T> WithProfile(TimeSeriesProfile profile) =>
        new(_configuration.WithProfile(profile), _timeZone);

    /// <summary>Returns a builder with the selected zone. Null uses UTC.</summary>
    public BoundedStepwiseNodaTimeSeriesGeneratorBuilder<T> WithTimeZone(DateTimeZone? timeZone) =>
        new(_configuration, timeZone);

    /// <summary>Returns a new series containing every slot from the start through the end.</summary>
    public NodaTimeSeries<T> Build() => new(_configuration.Build((granularity, profile) =>
        NodaTimeSeries<T>.Create(granularity, profile, timeZone: _timeZone).Source));
}

/// <summary>Configures deterministic missing observations in another generator's series.</summary>
public sealed class SparseNodaTimeSeriesGeneratorBuilder<T> : INodaTimeSeriesGenerator<T> where T : struct, INumber<T>
{
    private readonly INodaTimeSeriesGenerator<T> _source;
    private readonly int _seed;
    private readonly GenerationGaps _gaps;

    internal SparseNodaTimeSeriesGeneratorBuilder(INodaTimeSeriesGenerator<T> source, int seed = 0, GenerationGaps gaps = default)
    {
        if (source is BoundedStepwiseNodaTimeSeriesGeneratorBuilder<T>)
            throw new ArgumentException("Bounded stepwise generation cannot contain gaps.", nameof(source));
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _seed = seed;
        _gaps = gaps;
    }

    /// <summary>Selects the deterministic seed for gap decisions.</summary>
    public SparseNodaTimeSeriesGeneratorBuilder<T> WithSeed(int seed) => new(_source, seed, _gaps);

    /// <summary>Selects the probability that each observation will be omitted.</summary>
    public SparseNodaTimeSeriesGeneratorBuilder<T> WithGapProbability(double gapProbability) =>
        new(_source, _seed, _gaps.WithProbability(gapProbability));

    /// <summary>Omits observations in the half-open interval, without shifting the remaining instants.</summary>
    public SparseNodaTimeSeriesGeneratorBuilder<T> WithGap(Instant startInclusive, Instant endExclusive) =>
        new(_source, _seed, _gaps.WithGap(ToNative(startInclusive), ToNative(endExclusive)));

    /// <summary>Returns a new series retaining the source profile and zone rules.</summary>
    public NodaTimeSeries<T> Build() => new(_gaps.BuildSparse(_source.Build().Source, _seed));
}
