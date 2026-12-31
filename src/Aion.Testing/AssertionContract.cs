using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;

namespace Aion.Testing;

internal static class AssertionContract
{
    internal delegate bool TryGetObservation<TStamp, T>(TStamp timestamp, out T value);

    internal static void HasCount(int actual, int expectedCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(expectedCount);
        if (actual != expectedCount)
            Fail(FormattableString.Invariant($"Time series count mismatch. Expected {expectedCount}. Actual {actual}."));
    }

    internal static void HasGranularity(Granularity actual, Granularity expectedGranularity)
    {
        if (!Enum.IsDefined(expectedGranularity))
            throw new ArgumentOutOfRangeException(nameof(expectedGranularity));
        if (actual != expectedGranularity)
            Fail($"Time series granularity mismatch. Expected {expectedGranularity}. Actual {actual}.");
    }

    internal static void HasEndpoint<TStamp>(
        int count, Func<TStamp> getEndpoint, TStamp expected, string endpoint, Func<TStamp, string> format)
        where TStamp : IComparable<TStamp>
    {
        if (count == 0)
            Fail($"Time series {endpoint} date mismatch. Expected {format(expected)}. Actual absent (empty series).");

        var actual = getEndpoint();
        if (actual.CompareTo(expected) != 0)
            Fail($"Time series {endpoint} date mismatch. Expected {format(expected)}. Actual {format(actual)}.");
    }

    internal static void HasDateRange<TStamp>(
        int count, Func<TStamp> getFirst, Func<TStamp> getLast, TStamp expectedMinDate, TStamp expectedMaxDate,
        Func<TStamp, string> format)
        where TStamp : IComparable<TStamp>
    {
        if (expectedMinDate.CompareTo(expectedMaxDate) > 0)
            throw new ArgumentException("Minimum date must not be later than maximum date.", nameof(expectedMinDate));
        if (count == 0)
            Fail($"Time series date range mismatch. Expected [{format(expectedMinDate)}, {format(expectedMaxDate)}]. Actual absent (empty series).");

        var first = getFirst();
        var last = getLast();
        if (first.CompareTo(expectedMinDate) != 0 || last.CompareTo(expectedMaxDate) != 0)
            Fail($"Time series date range mismatch. Expected [{format(expectedMinDate)}, {format(expectedMaxDate)}]. Actual [{format(first)}, {format(last)}].");
    }

    internal static void ValueAt<TStamp, T>(
        TryGetObservation<TStamp, T> tryGet, TStamp timestamp, T expected, T tolerance, Func<TStamp, string> format)
        where T : struct, INumber<T>
    {
        ValidateTolerance(tolerance);
        if (!tryGet(timestamp, out var actual))
            Fail($"Time series missing value at {format(timestamp)}. Expected {Value(expected)}. Actual absent.");

        CloseTo("value mismatch", expected, actual, tolerance, () => $" at {format(timestamp)}");
    }

    internal static void HasNoValueAt<TStamp, T>(
        TryGetObservation<TStamp, T> tryGet, TStamp timestamp, Func<TStamp, string> format)
        where T : struct, INumber<T>
    {
        if (tryGet(timestamp, out var actual))
            Fail($"Time series unexpected value at {format(timestamp)}. Expected absent. Actual {Value(actual)}.");
    }

    internal static void AllValuesInRange<TStamp, T>(
        IEnumerable<(TStamp Timestamp, T Value)> points, T min, T max, Func<TStamp, string> format)
        where T : struct, INumber<T>
    {
        if (T.IsNaN(min))
            throw new ArgumentException("Minimum value must not be NaN.", nameof(min));
        if (T.IsNaN(max))
            throw new ArgumentException("Maximum value must not be NaN.", nameof(max));
        if (min > max)
            throw new ArgumentException("Minimum value must not be greater than maximum value.", nameof(min));

        foreach (var (timestamp, value) in points)
        {
            if (!(value >= min && value <= max))
                Fail($"Time series value outside expected range at {format(timestamp)}. Actual {Value(value)}. Range [{Value(min)}, {Value(max)}].");
        }
    }

    internal static void AllValuesGreaterThan<TStamp, T>(
        IEnumerable<(TStamp Timestamp, T Value)> points, T threshold, Func<TStamp, string> format)
        where T : struct, INumber<T>
    {
        if (T.IsNaN(threshold))
            throw new ArgumentOutOfRangeException(nameof(threshold), "Threshold must not be NaN.");

        foreach (var (timestamp, value) in points)
        {
            if (!(value > threshold))
                Fail($"Time series value not greater than threshold at {format(timestamp)}. Actual {Value(value)}. Threshold {Value(threshold)}.");
        }
    }

    internal static void AllValuesFinite<TStamp, T>(
        IEnumerable<(TStamp Timestamp, T Value)> points, Func<TStamp, string> format)
        where T : struct, INumber<T>
    {
        foreach (var (timestamp, value) in points)
        {
            if (!T.IsFinite(value))
                Fail($"Time series nonfinite value at {format(timestamp)}. Expected finite. Actual {Value(value)}.");
        }
    }

    internal static void IsMonotonic<TStamp, T>(
        IEnumerable<(TStamp Timestamp, T Value)> points, bool ascending, Func<TStamp, string> format)
        where T : struct, INumber<T>
    {
        using var enumerator = points.GetEnumerator();
        if (!enumerator.MoveNext())
            return;

        var previous = enumerator.Current;
        while (enumerator.MoveNext())
        {
            var current = enumerator.Current;
            if (!(ascending ? current.Value >= previous.Value : current.Value <= previous.Value))
            {
                var order = ascending ? "nondecreasing" : "nonincreasing";
                var comparison = ascending ? ">=" : "<=";
                Fail($"Time series is not {order} at {format(current.Timestamp)}. Expected {comparison} {Value(previous.Value)} (at {format(previous.Timestamp)}). Actual {Value(current.Value)}.");
            }

            previous = current;
        }
    }

    private static void ValidateTolerance<T>(T tolerance) where T : struct, INumber<T>
    {
        if (!T.IsFinite(tolerance) || tolerance < T.Zero)
            throw new ArgumentOutOfRangeException(nameof(tolerance), "Tolerance must be finite and nonnegative.");
    }

    internal static void SummaryCloseTo<T, TAggregator>(
        Func<IEnumerable<T>> values, string summary, T expected, T tolerance, bool allowEmpty = false)
        where T : struct, INumber<T>
        where TAggregator : struct, IAggregator<T, T>
    {
        ValidateTolerance(tolerance);
        var aggregator = new TAggregator();
        aggregator.Reset();
        var count = 0;
        foreach (var value in values())
        {
            aggregator.Add(value);
            count++;
        }

        if (count == 0 && !allowEmpty)
            Fail($"Time series {summary} mismatch. Expected {Value(expected)}. Actual absent (empty series). Tolerance {Value(tolerance)}.");

        CloseTo($"{summary} mismatch", expected, aggregator.Complete(count), tolerance);
    }

    internal static void HasChangePointCount<TStamp, T>(
        int count, Func<TStamp> getFirst, Func<TStamp> getLast, Func<IEnumerable<T>> values,
        TStamp startInclusive, TStamp endInclusive, int expectedCount, Func<TStamp, string> format)
        where TStamp : IComparable<TStamp>
        where T : struct, INumber<T>
    {
        ArgumentOutOfRangeException.ThrowIfNegative(expectedCount);
        if (endInclusive.CompareTo(startInclusive) < 0)
            throw new ArgumentException("End must not be earlier than start.", nameof(endInclusive));
        HasDateRange(count, getFirst, getLast, startInclusive, endInclusive, format);

        var actual = 0;
        var previous = default(T);
        foreach (var value in values())
        {
            if (actual == 0 || !TimeSeries<T>.SameRunValue(previous, value))
                actual++;
            previous = value;
        }

        if (actual != expectedCount)
            Fail(FormattableString.Invariant($"Time series change-point count mismatch over [{format(startInclusive)}, {format(endInclusive)}]. Expected {expectedCount}. Actual {actual}."));
    }

    private static void CloseTo<T>(
        string operation, T expected, T actual, T tolerance, Func<string>? location = null)
        where T : struct, INumber<T>
    {
        if (expected == actual)
            return;

        var difference = "undefined for nonfinite values";
        if (T.IsFinite(expected) && T.IsFinite(actual))
        {
            try
            {
                var distance = actual > expected ? checked(actual - expected) : checked(expected - actual);
                if (distance <= tolerance)
                    return;
                difference = Value(distance);
            }
            catch (OverflowException)
            {
                difference = "outside the numeric type's range";
            }
        }

        Fail($"Time series {operation}{location?.Invoke()}. Expected {Value(expected)}. Actual {Value(actual)}. Difference {difference}. Tolerance {Value(tolerance)}.");
    }

    private static string Value<T>(T value) where T : struct, INumber<T> =>
        value.ToString(null, CultureInfo.InvariantCulture);

    [DoesNotReturn]
    private static void Fail(string message) => throw new TimeSeriesAssertionException(message);
}
