using System.Numerics;

namespace Aion.Generation;

internal readonly record struct GenerationGaps
{
    private double Probability { get; init; }
    private (DateTimeOffset StartInclusive, DateTimeOffset EndExclusive)[]? Ranges { get; init; }

    internal GenerationGaps WithProbability(double gapProbability)
    {
        if (!(gapProbability is >= 0 and <= 1))
            throw new ArgumentOutOfRangeException(nameof(gapProbability), "Gap probability must be between 0 and 1.");

        return this with { Probability = gapProbability };
    }

    internal GenerationGaps WithGap(DateTimeOffset startInclusive, DateTimeOffset endExclusive)
    {
        if (endExclusive <= startInclusive)
            throw new ArgumentOutOfRangeException(nameof(endExclusive), "A gap must have positive length.");

        return this with { Ranges = [.. Ranges ?? [], (startInclusive, endExclusive)] };
    }

    internal void Apply<T>(TimeSeries<T> series, int seed) where T : struct, INumber<T>
    {
        if (Probability == 0 && Ranges is null)
            return;

        var random = Probability > 0 ? new Random(seed) : null;
        List<DateTimeOffset> missing = [];
        foreach (var point in series.GetUtcPoints())
        {
            // Draw for every observation, including those in explicit gaps.
            if ((random is not null && random.NextDouble() < Probability) || Contains(point.Timestamp))
                missing.Add(point.Timestamp);
        }

        foreach (var timestamp in missing)
            series.Remove(timestamp);
    }

    private bool Contains(DateTimeOffset timestamp)
    {
        if (Ranges is not null)
            foreach (var gap in Ranges)
                if (timestamp >= gap.StartInclusive && timestamp < gap.EndExclusive)
                    return true;
        return false;
    }

    internal TimeSeries<T> BuildSparse<T>(TimeSeries<T> source, int seed) where T : struct, INumber<T>
    {
        var series = source.Snapshot();
        Apply(series, seed);
        return series;
    }
}

internal static class GenerationComposition
{
    internal static TimeSeries<T> Combine<T>(TimeSeries<T> left, TimeSeries<T> right, Func<T, T, T> combine)
        where T : struct, INumber<T>
    {
        if (left.Granularity != right.Granularity)
            throw new InvalidOperationException("Composite generators must use the same granularity.");

        var series = new TimeSeries<T>(left.Granularity, left.Profile, Math.Min(left.Count, right.Count), left.Calendar);
        using var rightPoints = right.GetUtcPoints().GetEnumerator();
        var hasRight = rightPoints.MoveNext();
        foreach (var point in left.GetUtcPoints())
        {
            while (hasRight && rightPoints.Current.Timestamp < point.Timestamp)
                hasRight = rightPoints.MoveNext();
            if (!hasRight)
                break;
            if (rightPoints.Current.Timestamp == point.Timestamp)
                series[point.Timestamp] = combine(point.Value, rightPoints.Current.Value);
        }

        return series;
    }
}
