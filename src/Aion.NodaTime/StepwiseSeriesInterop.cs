using System.Numerics;
using NodaTime;

namespace Aion.NodaTime;

/// <summary>Live views and independent copies of bounded series. Neither operation changes bucket boundaries.</summary>
public static class StepwiseSeriesInterop
{
    /// <summary>Shares the same mutable bounded series, including future range expansions.</summary>
    public static NodaStepwiseTimeSeries<T> AsNodaTimeSeries<T>(this StepwiseTimeSeries<T> source)
        where T : struct, INumber<T> => new(source);

    /// <summary>Shares the same mutable bounded series, including future range expansions.</summary>
    public static StepwiseTimeSeries<T> AsDateTimeOffsetSeries<T>(this NodaStepwiseTimeSeries<T> source)
        where T : struct, INumber<T>
    {
        ArgumentNullException.ThrowIfNull(source);
        return source.Source;
    }

    /// <summary>Exposes a live view without granting write access.</summary>
    public static IReadOnlyNodaStepwiseTimeSeries<T> AsNodaTimeSeries<T>(this IReadOnlyStepwiseTimeSeries<T> source)
        where T : struct, INumber<T> =>
        new NodaView<T>(new(Owner(source) ?? throw new NotSupportedException("A live view requires Aion storage.")));

    /// <summary>Exposes a live view without granting write access.</summary>
    public static IReadOnlyStepwiseTimeSeries<T> AsDateTimeOffsetSeries<T>(this IReadOnlyNodaStepwiseTimeSeries<T> source)
        where T : struct, INumber<T> =>
        new NativeView<T>(Owner(source) ?? throw new NotSupportedException("A live view requires Aion storage."));

    /// <summary>Copies the logical range and values into a new bounded series.</summary>
    public static NodaStepwiseTimeSeries<T> ToNodaTimeSeries<T>(this IReadOnlyStepwiseTimeSeries<T> source)
        where T : struct, INumber<T>
    {
        if (Owner(source) is { } owner)
            return new(owner.Snapshot());
        var copy = ((IReadOnlyTimeSeries<T>)source).ToNodaTimeSeries();
        if (copy.MinDate != InstantConversion.ToInstant(source.LogicalRangeStart) ||
            copy.MaxDate != InstantConversion.ToInstant(source.LogicalRangeEnd) || copy.Count != source.LogicalSlotCount)
            throw new InvalidOperationException("The observations do not cover the declared range.");
        return new(StepwiseTimeSeries<T>.FromResult(copy.Source));
    }

    /// <summary>Copies the logical range and values into a new bounded series.</summary>
    public static StepwiseTimeSeries<T> ToDateTimeOffsetSeries<T>(this IReadOnlyNodaStepwiseTimeSeries<T> source)
        where T : struct, INumber<T>
    {
        if (Owner(source) is { } owner)
            return owner.Snapshot();
        var copy = ((IReadOnlyNodaTimeSeries<T>)source).ToDateTimeOffsetSeries();
        if (copy.MinUtcTicks != InstantConversion.ToUtcTicks(source.LogicalRangeStart) ||
            copy.MaxUtcTicks != InstantConversion.ToUtcTicks(source.LogicalRangeEnd) || copy.Count != source.LogicalSlotCount)
            throw new InvalidOperationException("The observations do not cover the declared range.");
        return StepwiseTimeSeries<T>.FromResult(copy);
    }

    internal static TimeSeries<T>? TryGetStorage<T>(IReadOnlyStepwiseTimeSeries<T> source)
        where T : struct, INumber<T> => Owner(source)?.Storage;

    internal static TimeSeries<T>? TryGetStorage<T>(IReadOnlyNodaStepwiseTimeSeries<T> source)
        where T : struct, INumber<T> => Owner(source)?.Storage;

    private static StepwiseTimeSeries<T>? Owner<T>(IReadOnlyStepwiseTimeSeries<T> source)
        where T : struct, INumber<T> => source switch
    {
        StepwiseTimeSeries<T> series => series,
        NativeView<T> view => view.Source,
        null => throw new ArgumentNullException(nameof(source)),
        _ => null
    };

    private static StepwiseTimeSeries<T>? Owner<T>(IReadOnlyNodaStepwiseTimeSeries<T> source)
        where T : struct, INumber<T> => source switch
    {
        NodaStepwiseTimeSeries<T> series => series.Source,
        NodaView<T> view => view.Source.Source,
        null => throw new ArgumentNullException(nameof(source)),
        _ => null
    };

    private sealed class NativeView<T>(StepwiseTimeSeries<T> source) : IReadOnlyStepwiseTimeSeries<T>, ISeriesView<T>
        where T : struct, INumber<T>
    {
        internal StepwiseTimeSeries<T> Source => source;
        IReadOnlyTimeSeries<T> ISeriesView<T>.Data => source;
        public Granularity Granularity => source.Granularity;
        public AlignMode AlignMode => source.AlignMode;
        public TimeSeriesProfile Profile => source.Profile;
        public string? CalendarId => source.CalendarId;
        public string? CalendarVersion => source.CalendarVersion;
        public DateTimeOffset MinDate => source.MinDate;
        public DateTimeOffset MaxDate => source.MaxDate;
        public DateTimeOffset LogicalRangeStart => source.LogicalRangeStart;
        public DateTimeOffset LogicalRangeEnd => source.LogicalRangeEnd;
        public int LogicalSlotCount => source.LogicalSlotCount;
        public int ChangePointCount => source.ChangePointCount;
        public int Count => source.Count;
        public T this[DateTimeOffset timestamp] => source[timestamp];
        public bool TryGetValue(DateTimeOffset timestamp, out T value) => source.TryGetValue(timestamp, out value);
        public TimeZoneInfo? TimeZone => source.TimeZone;
        public IEnumerable<TimeSeriesPoint<T>> GetPoints() => source.GetPoints();
        public IEnumerable<TimeSeriesPoint<T>> GetUtcPoints() => source.GetUtcPoints();
        public IEnumerable<T> GetValues() => source.GetValues();
        public IEnumerable<TimeSeriesPoint<T>> GetChangePoints() => source.GetChangePoints();
    }

    private sealed class NodaView<T>(NodaStepwiseTimeSeries<T> source) : IReadOnlyNodaStepwiseTimeSeries<T>
        where T : struct, INumber<T>
    {
        internal NodaStepwiseTimeSeries<T> Source => source;
        public Granularity Granularity => source.Granularity;
        public AlignMode AlignMode => source.AlignMode;
        public TimeSeriesProfile Profile => source.Profile;
        public string? CalendarId => source.CalendarId;
        public string? CalendarVersion => source.CalendarVersion;
        public Instant MinDate => source.MinDate;
        public Instant MaxDate => source.MaxDate;
        public Instant LogicalRangeStart => source.LogicalRangeStart;
        public Instant LogicalRangeEnd => source.LogicalRangeEnd;
        public int LogicalSlotCount => source.LogicalSlotCount;
        public int ChangePointCount => source.ChangePointCount;
        public int Count => source.Count;
        public T this[Instant timestamp] => source[timestamp];
        public bool TryGetValue(Instant timestamp, out T value) => source.TryGetValue(timestamp, out value);
        public DateTimeZone? TimeZone => source.TimeZone;
        public IEnumerable<NodaTimeSeriesPoint<T>> GetPoints() => source.GetPoints();
        public IEnumerable<ZonedTimeSeriesPoint<T>> GetZonedPoints() => source.GetZonedPoints();
        public IEnumerable<T> GetValues() => source.GetValues();
        public IEnumerable<NodaTimeSeriesPoint<T>> GetChangePoints() => source.GetChangePoints();
    }
}
