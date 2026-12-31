# Testing Aion code

`Aion.Testing` checks existing series using `TimeSeriesAssert` or FluentAssertions-style `series.Should()`. It does not install generators. For deterministic fixtures, add the separate [generation package](generation.md).

## Install from the preview checkout

Add the reference that matches your timestamp API:

```bash
dotnet add reference path/to/Aion/src/Aion.Testing/Aion.Testing.csproj
# For NodaTime, use this reference instead:
dotnet add reference path/to/Aion/src/Aion.NodaTime.Testing/Aion.NodaTime.Testing.csproj
```

## Static assertions

`TimeSeriesAssert` accepts `IReadOnlyTimeSeries<T>` with `DateTimeOffset` timestamps. `NodaTimeSeriesAssert`
accepts `IReadOnlyNodaTimeSeries<T>` with `Instant` timestamps. Neither static API needs a runner,
assertion scope or generator. A failed expectation throws `Aion.Testing.TimeSeriesAssertionException`
with invariant diagnostics; an invalid input such as reversed bounds or a nonfinite tolerance throws
an argument exception.

```csharp
using Aion;
using Aion.Testing;

var start = DateTimeOffset.UnixEpoch;
var expected = TimeSeries<double>.Create(Granularity.Hour);
var actual = TimeSeries<double>.Create(Granularity.Hour);
expected.SetSegment(start, start.AddHours(3), value: 5.0);
actual.SetSegment(start, start.AddHours(3), value: 5.01);

TimeSeriesAssert.Equal(expected, actual, tolerance: 0.05);
TimeSeriesAssert.ValueAtCloseTo(actual, start.AddHours(1), expectedValue: 5.0, tolerance: 0.05);
TimeSeriesAssert.HasCount(actual, 3);
TimeSeriesAssert.HasNoValueAt(actual, start.AddHours(3));
TimeSeriesAssert.MeanCloseTo(actual, expectedMean: 5.0, tolerance: 0.05);
```

Both static APIs check count, emptiness, granularity, first and last present timestamps,
exact and tolerant point values, absence, inclusive range, strict lower bound, positivity,
finiteness, and nondecreasing or nonincreasing order. Universal checks pass on an empty series
and skip gaps, not stored zeros. A bounded stepwise check (`HasChangePointCount`) verifies the
first and last observations and counts the first observation and each value change through the
inclusive end, using Aion's run equality (which distinguishes positive and negative zero).
An unchanged end is not a new change point. This check assumes contiguous input; it does not
establish continuity.

The sum of an empty series is zero; missing extrema, mean, or requested endpoints fail.
Summaries use Aion's accumulators and numeric type `T`, including its normal rounding and overflow
behavior. Integer means truncate toward zero. Point and summary tolerances are absolute,
nonnegative and finite. For those comparisons, equal infinities match and NaN never matches.
Use `AllValuesFinite` when nonfinite observations are not allowed.

## Fluent assertions

Import `Aion.Testing` to use Aion-specific FluentAssertions extensions.

```csharp
actual.Should()
    .HaveGranularity(Granularity.Hour)
    .And.HaveCount(3)
    .And.ContainValueAt(start.AddHours(2), expectedValue: 5.0, tolerance: 0.05)
    .And.BeEquivalentTo(expected, tolerance: 0.05)
    .And.HaveNoGaps();
```

## NodaTime instants

Use `Instant` even when two observations share a wall-clock time. The ISO UTC timestamp in a failure
identifies the exact observation.

```csharp
using Aion.NodaTime;
using Aion.NodaTime.Testing;
using NodaTime;

var berlin = DateTimeZoneProviders.Tzdb["Europe/Berlin"];
var first = Instant.FromUtc(2026, 10, 25, 0, 0);
var second = first + Duration.FromHours(1);
var zoned = NodaTimeSeries<int>.Create(Granularity.Hour, timeZone: berlin);
zoned[first] = 0;
zoned[second] = 7;

IReadOnlyNodaTimeSeries<int> readings = zoned;
NodaTimeSeriesAssert.HasDateRange(readings, first, second);
NodaTimeSeriesAssert.ValueAt(readings, first, 0);
NodaTimeSeriesAssert.ValueAt(readings, second, 7);
```
