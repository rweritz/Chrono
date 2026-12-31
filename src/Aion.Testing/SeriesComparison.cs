using System.Globalization;
using System.Numerics;
using System.Text;

namespace Aion.Testing;

// Shared static comparison contract. Observations are merged by instant in one
// pass so a single missing reading does not shift later comparisons.
internal static class SeriesComparison
{
    internal const int SampleSize = 10;

    internal static void Equal<TStamp, T>(
        Granularity expectedGranularity, Granularity actualGranularity,
        IEnumerable<(TStamp Timestamp, T Value)> expected, IEnumerable<(TStamp Timestamp, T Value)> actual,
        ValueTolerance<T> tolerance, Func<TStamp, string> formatExpected, Func<TStamp, string> formatActual)
        where TStamp : IComparable<TStamp>
        where T : struct, INumber<T>
    {
        if (expectedGranularity != actualGranularity)
            throw new TimeSeriesAssertionException(
                $"Time series granularity mismatch. Expected {expectedGranularity}. Actual {actualGranularity}. Observations were not compared.");

        var report = new DifferenceReport("instant");
        Merge(expected, actual,
            (timestamp, value) => report.Add($"missing at {formatExpected(timestamp)}. Expected {tolerance.Format(value)}. Actual absent."),
            (timestamp, value) => report.Add($"unexpected at {formatActual(timestamp)}. Expected absent. Actual {tolerance.Format(value)}."),
            (timestamp, e, a) =>
            {
                if (!tolerance.Matches(e, a, out var detail))
                    report.Add($"value mismatch at {formatExpected(timestamp)}. {detail}");
            });
        report.ThrowIfAny("Time series observations differ");
    }

    internal static void TimestampsEqual<TStamp, T>(
        IEnumerable<(TStamp Timestamp, T Value)> expected, IEnumerable<(TStamp Timestamp, T Value)> actual,
        Func<TStamp, string> formatExpected, Func<TStamp, string> formatActual)
        where TStamp : IComparable<TStamp>
    {
        var report = new DifferenceReport("instant");
        Merge(expected, actual,
            (timestamp, _) => report.Add($"missing at {formatExpected(timestamp)}."),
            (timestamp, _) => report.Add($"unexpected at {formatActual(timestamp)}."),
            static (_, _, _) => { });
        report.ThrowIfAny("Time series timestamps differ");
    }

    internal static void ValuesEqual<T>(IEnumerable<T> expected, IEnumerable<T> actual, ValueTolerance<T> tolerance)
        where T : struct, INumber<T>
    {
        var report = new DifferenceReport("position");
        using var e = expected.GetEnumerator();
        using var a = actual.GetEnumerator();
        bool hasExpected = e.MoveNext(), hasActual = a.MoveNext();
        for (long index = 0; hasExpected || hasActual; index++)
        {
            var at = index.ToString(CultureInfo.InvariantCulture);
            if (!hasActual)
                report.Add($"missing at index {at}. Expected {tolerance.Format(e.Current)}. Actual absent.");
            else if (!hasExpected)
                report.Add($"unexpected at index {at}. Expected absent. Actual {tolerance.Format(a.Current)}.");
            else if (!tolerance.Matches(e.Current, a.Current, out var detail))
                report.Add($"value mismatch at index {at}. {detail}");

            if (hasExpected)
                hasExpected = e.MoveNext();
            if (hasActual)
                hasActual = a.MoveNext();
        }

        report.ThrowIfAny("Time series values differ");
    }

    internal static void CalendarEqual(CalendarIdentity expected, CalendarIdentity actual)
    {
        if (expected != actual)
            throw new TimeSeriesAssertionException($"Time series calendar mismatch. Expected {expected}. Actual {actual}.");
    }

    // The calendar metadata a read-only series exposes: zone ID, rule version and whether the
    // timestamp API's own zone type can supply the rules.
    internal readonly record struct CalendarIdentity(string Id, string? Version, bool RulesAvailable, string RulesType)
    {
        public override string ToString() =>
            $"{Id} (version {Version ?? "unspecified"}, {RulesType} rules {(RulesAvailable ? "available" : "unavailable")})";
    }

    // Walks both ordered sequences once. Equal instants (regardless of offset) are paired.
    private static void Merge<TStamp, T>(
        IEnumerable<(TStamp Timestamp, T Value)> expected, IEnumerable<(TStamp Timestamp, T Value)> actual,
        Action<TStamp, T> missing, Action<TStamp, T> unexpected, Action<TStamp, T, T> paired)
        where TStamp : IComparable<TStamp>
    {
        using var e = expected.GetEnumerator();
        using var a = actual.GetEnumerator();
        bool hasExpected = e.MoveNext(), hasActual = a.MoveNext();
        while (hasExpected || hasActual)
        {
            var order = !hasActual ? -1 : !hasExpected ? 1 : e.Current.Timestamp.CompareTo(a.Current.Timestamp);
            if (order < 0)
            {
                missing(e.Current.Timestamp, e.Current.Value);
                hasExpected = e.MoveNext();
            }
            else if (order > 0)
            {
                unexpected(a.Current.Timestamp, a.Current.Value);
                hasActual = a.MoveNext();
            }
            else
            {
                paired(e.Current.Timestamp, e.Current.Value, a.Current.Value);
                hasExpected = e.MoveNext();
                hasActual = a.MoveNext();
            }
        }
    }

    // Counts every difference but retains only the first SampleSize descriptions.
    private sealed class DifferenceReport(string unit)
    {
        private readonly List<string> _sample = new(SampleSize);
        private long _total;

        internal void Add(string difference)
        {
            if (_sample.Count < SampleSize)
                _sample.Add(difference);
            _total++;
        }

        internal void ThrowIfAny(string heading)
        {
            if (_total == 0)
                return;

            var message = new StringBuilder();
            message.Append(CultureInfo.InvariantCulture, $"{heading}: {_total} differing {unit}{(_total == 1 ? "" : "s")}.");
            if (_total > _sample.Count)
                message.Append(CultureInfo.InvariantCulture, $" Showing the first {_sample.Count}.");
            foreach (var line in _sample)
                message.Append(Environment.NewLine).Append("  ").Append(line);
            if (_total > _sample.Count)
                message.Append(Environment.NewLine).Append(CultureInfo.InvariantCulture, $"  ... {_total - _sample.Count} more omitted.");
            throw new TimeSeriesAssertionException(message.ToString());
        }
    }
}
