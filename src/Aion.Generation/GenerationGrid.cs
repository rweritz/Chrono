using System.Numerics;

namespace Aion.Generation;

internal static class GenerationGrid
{
    internal static void FillCount<T>(TimeSeries<T> series, DateTimeOffset start, int count, IGeneratorStrategy<T> strategy)
        where T : struct, INumber<T>
    {
        if (count == 0)
            return;

        if (series.Granularity == Granularity.NonStandard)
        {
            for (var i = 0; i < count; i++)
                series[start.AddDays(i)] = strategy.GetValue(i);
            return;
        }

        var index = 0;
        foreach (var timestamp in Boundaries(series, start, roundUp: false))
        {
            series[timestamp] = strategy.GetValue(index++);
            if (index == count)
                return;
        }

        throw new ArgumentOutOfRangeException(nameof(count), "Requested observations extend past the supported timestamp range.");
    }

    internal static void FillWindow<T>(TimeSeries<T> series, DateOnly first, DateOnly next, IGeneratorStrategy<T> strategy)
        where T : struct, INumber<T>
    {
        if (series.Granularity == Granularity.NonStandard)
            throw new InvalidOperationException("A local window requires a regular grid.");

        var start = Resolve(first);
        var end = Resolve(next);
        if (start >= end)
            return;

        var index = 0;
        foreach (var timestamp in Boundaries(series, start, roundUp: true))
        {
            if (timestamp >= end)
                break;
            series[timestamp] = strategy.GetValue(index++);
        }

        DateTimeOffset Resolve(DateOnly day) =>
            series.Calendar?.ResolveLocalBoundary(day) ?? new(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
    }

    internal static void ValidateAlignment<T>(TimeSeries<T> series, DateTimeOffset timestamp)
        where T : struct, INumber<T>
    {
        if (series.Granularity >= Granularity.HalfDay && series.Calendar is { } calendar)
            calendar.Validate(timestamp, series.Granularity);
        else
            _ = PeriodGeometry.ToSlot(timestamp, series.Granularity);
    }

    internal static IEnumerable<DateTimeOffset> Boundaries<T>(TimeSeries<T> series, DateTimeOffset start, bool roundUp)
        where T : struct, INumber<T>
    {
        var granularity = series.Granularity;
        if (granularity >= Granularity.HalfDay && series.Calendar is { } calendar)
        {
            if (!roundUp)
                calendar.Validate(start, granularity);
            foreach (var timestamp in calendar.Boundaries(start, granularity))
                if (timestamp >= start)
                    yield return timestamp;
            yield break;
        }

        var grid = new PeriodGeometry.SlotGrid(granularity);
        var slot = roundUp ? grid.FloorSlot(start) : grid.ToSlot(start);
        var last = grid.FloorSlot(DateTimeOffset.MaxValue);
        for (; slot <= last; slot++)
        {
            var timestamp = new DateTimeOffset(grid.UtcTicksFromSlot(slot), TimeSpan.Zero);
            if (timestamp >= start)
                yield return timestamp;
        }
    }
}
