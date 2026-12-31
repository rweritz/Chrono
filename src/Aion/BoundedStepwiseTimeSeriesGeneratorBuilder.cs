using System.Numerics;

namespace Aion;

/// <summary>Configures an unbroken regular grid with an initial value, optional changes and inclusive bounds.</summary>
public sealed class BoundedStepwiseTimeSeriesGeneratorBuilder<T> : ITimeSeriesGenerator<T>
    where T : struct, INumber<T>
{
    private readonly Granularity _granularity;
    private readonly DateTimeOffset _startInclusive;
    private readonly DateTimeOffset _endInclusive;
    private readonly T _initialValue;
    private readonly (DateTimeOffset Timestamp, T Value)[] _changes;
    private TimeSeriesProfile _profile = TimeSeriesProfile.Performance;
    private TimeZoneInfo? _timeZone;

    internal BoundedStepwiseTimeSeriesGeneratorBuilder(Granularity granularity,
        DateTimeOffset startInclusive, DateTimeOffset endInclusive, T initialValue,
        (DateTimeOffset Timestamp, T Value)[] changes)
    {
        if (granularity == Granularity.NonStandard)
            throw new ArgumentException("Bounded stepwise generation requires a regular grid.", nameof(granularity));
        if (endInclusive < startInclusive)
            throw new ArgumentOutOfRangeException(nameof(endInclusive), "End must not be earlier than start.");
        ArgumentNullException.ThrowIfNull(changes);

        _granularity = granularity;
        _startInclusive = startInclusive;
        _endInclusive = endInclusive;
        _initialValue = initialValue;
        _changes = changes.ToArray();
        var previous = startInclusive;
        foreach (var change in _changes)
        {
            if (change.Timestamp <= previous || change.Timestamp > endInclusive)
                throw new ArgumentException("Changes must be strictly increasing, after the start and at or before the end.",
                    nameof(changes));
            previous = change.Timestamp;
        }
    }

    /// <summary>Returns a builder with the selected storage profile.</summary>
    public BoundedStepwiseTimeSeriesGeneratorBuilder<T> WithProfile(TimeSeriesProfile profile)
    {
        var builder = (BoundedStepwiseTimeSeriesGeneratorBuilder<T>)MemberwiseClone();
        builder._profile = profile;
        return builder;
    }

    /// <summary>Returns a builder with the selected time zone. Null and UTC-equivalent zones use canonical UTC.</summary>
    public BoundedStepwiseTimeSeriesGeneratorBuilder<T> WithTimeZone(TimeZoneInfo? timeZone)
    {
        var builder = (BoundedStepwiseTimeSeriesGeneratorBuilder<T>)MemberwiseClone();
        builder._timeZone = timeZone;
        return builder;
    }

    /// <summary>Returns a new series containing every slot from the start through the end.</summary>
    public TimeSeries<T> Build() => Build((granularity, profile) => TimeSeries<T>.Create(granularity, profile, timeZone: _timeZone));

    internal TimeSeries<T> Build(Func<Granularity, TimeSeriesProfile, TimeSeries<T>> create)
    {
        var series = create(_granularity, _profile);
        GenerationGrid.ValidateAlignment(series, _endInclusive);
        foreach (var change in _changes)
            GenerationGrid.ValidateAlignment(series, change.Timestamp);

        var value = _initialValue;
        var index = 0;
        foreach (var timestamp in GenerationGrid.Boundaries(series, _startInclusive, roundUp: false))
        {
            if (timestamp > _endInclusive)
                break;
            if (index < _changes.Length && timestamp == _changes[index].Timestamp)
                value = _changes[index++].Value;
            series[timestamp] = value;
            if (timestamp == _endInclusive)
                return series;
        }

        throw new InvalidOperationException("The inclusive end was not reached on the selected grid.");
    }
}
