using System.Numerics;

namespace Aion;

/// <summary>A live view over another series of the same timestamp API.</summary>
internal interface IViewOf<out TSeries>
{
    TSeries Data { get; }
}

/// <summary>Arithmetic shared by the metadata views of both timestamp APIs.</summary>
internal static class MetadataViews
{
    internal static TSeries Unwrap<TSeries>(TSeries source)
    {
        while (source is IViewOf<TSeries> view)
            source = view.Data;
        return source;
    }

    /// <summary>
    /// Uses shared storage when both sides have it. Otherwise merges ordered points by
    /// <typeparamref name="TKey"/>, converting only matching timestamps to UTC ticks.
    /// </summary>
    internal static TimeSeries<T> Combine<T, TKey, TOp>(
        TimeSeries<T>? leftStorage, Granularity leftGranularity, string leftCalendarId,
        IEnumerable<(TKey Timestamp, T Value)> leftPoints,
        TimeSeries<T>? rightStorage, Granularity rightGranularity, string rightCalendarId,
        IEnumerable<(TKey Timestamp, T Value)> rightPoints,
        Func<TKey, long> toUtcTicks, TOp op)
        where T : struct, INumber<T>
        where TKey : IComparable<TKey>
        where TOp : struct, INumericOperator<T>
    {
        if (leftStorage is not null && rightStorage is not null)
            return leftStorage.Combine(rightStorage, MissingValuePolicy.Intersection, op);
        if (leftGranularity != rightGranularity)
            throw new InvalidOperationException("Granularities must match.");

        if (leftStorage?.Calendar is not null || rightStorage?.Calendar is not null ||
            leftCalendarId != SeriesCalendar.UtcId || rightCalendarId != SeriesCalendar.UtcId)
            throw new InvalidOperationException("Calendar rules must be available to combine zoned observations.");
        var result = leftGranularity == Granularity.NonStandard
            ? TimeSeries<T>.CreateIrregular()
            : TimeSeries<T>.Create(leftGranularity, TimeSeriesProfile.Balanced);
        using var a = leftPoints.GetEnumerator();
        using var b = rightPoints.GetEnumerator();
        bool hasLeft = a.MoveNext(), hasRight = b.MoveNext();
        while (hasLeft && hasRight)
        {
            int order = a.Current.Timestamp.CompareTo(b.Current.Timestamp);
            if (order == 0)
                result.SetAtTicks(toUtcTicks(a.Current.Timestamp), op.Apply(a.Current.Value, b.Current.Value));
            if (order <= 0)
                hasLeft = a.MoveNext();
            if (order >= 0)
                hasRight = b.MoveNext();
        }
        return result;
    }
}
