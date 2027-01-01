# Testing Aion code

`Aion.Assertions` checks existing series using `TimeSeriesAssert` or FluentAssertions-style `series.Should()`. For deterministic fixtures, use the [generators](generation.md) in `Aion` or `Aion.NodaTime`. The assertion packages already depend on them.

## Install from the preview checkout

Add the reference that matches your timestamp API:

```bash
dotnet add reference path/to/Aion/src/Aion.Assertions/Aion.Assertions.csproj
# For NodaTime, use this reference instead:
dotnet add reference path/to/Aion/src/Aion.NodaTime.Assertions/Aion.NodaTime.Assertions.csproj
```

## Migrate from the Testing packages

The preview changes both the package IDs and the namespaces. Replace each reference and its corresponding import, then rebuild. Assertion types and calls stay the same.

| Before | After |
| --- | --- |
| `<PackageReference Include="Aion.Testing" />` | `<PackageReference Include="Aion.Assertions" />` |
| `using Aion.Testing;` | `using Aion.Assertions;` |
| `<PackageReference Include="Aion.NodaTime.Testing" />` | `<PackageReference Include="Aion.NodaTime.Assertions" />` |
| `using Aion.NodaTime.Testing;` | `using Aion.NodaTime.Assertions;` |

The examples omit versions. Use matching versions of all Aion packages. For NodaTime, the assertion package brings in `Aion.Assertions` for shared types such as `TimeSeriesAssertionException`. If you only generate fixtures, remove the assertion references and use [the core generators](generation.md).

## Static assertions

`TimeSeriesAssert` accepts `IReadOnlyTimeSeries<T>` with `DateTimeOffset` timestamps. `NodaTimeSeriesAssert`
accepts `IReadOnlyNodaTimeSeries<T>` with `Instant` timestamps. Neither static API needs a runner,
assertion scope or generator. A failed expectation throws `Aion.Assertions.TimeSeriesAssertionException`
with invariant diagnostics; an invalid input such as reversed bounds or a nonfinite tolerance throws
an argument exception.

```csharp
using Aion;
using Aion.Assertions;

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
first and last observations and counts the points returned by the public `GetChangePoints()`
through the inclusive end: the first observation, each value change, and each observation after
a gap. Run equality distinguishes positive and negative zero. An unchanged end is not a new change
point. The check does not establish continuity, and it throws `NotSupportedException` for
irregular series.

The sum of an empty series is zero; missing extrema, mean, or requested endpoints fail.
Summaries use Aion's accumulators and numeric type `T`, including its normal rounding and overflow
behavior. Integer means truncate toward zero. Point and summary tolerances are absolute,
nonnegative and finite. For those comparisons, equal infinities match and NaN never matches.
Use `AllValuesFinite` when nonfinite observations are not allowed.

## Comparing series

`Equal` checks the granularity, then merges both series by instant in a single pass. Storage profiles,
presentation offsets and calendar metadata do not matter. A missing instant, an unexpected instant and
a differing value each count once, so one absent reading does not shift later comparisons. A failure
states the total and lists the first ten differences with their instants, then the omitted count. Value
mismatches include the expected and actual values, their difference and the applicable tolerance. A
granularity mismatch fails before observations are compared. There is no time tolerance or resampling.

| Overload | A finite value passes when |
| --- | --- |
| `Equal(expected, actual)` | it equals the expected value |
| `Equal(expected, actual, tolerance)` | `abs(actual - expected) <= tolerance` |
| `Equal(expected, actual, absoluteTolerance, relativeTolerance)` | `abs(actual - expected) <= max(absoluteTolerance, relativeTolerance * abs(expected))` |

The relative tolerance is a fraction (`0.01` is 1%) and also applies to integer series. At an expected
zero only the absolute tolerance applies. Zero tolerances mean exact equality. Negative or nonfinite
tolerances throw `ArgumentOutOfRangeException` before any observation is read. Integer and decimal
values are compared exactly, using the shortest decimal form of the relative tolerance, so extreme
values neither overflow nor lose precision. Floating-point values are compared in their own type.
Identical infinities and positive and negative zero match. NaN never matches, not even NaN, and
other nonfinite pairs fail. Point lookups such as `ValueAtCloseTo` follow the same value rules.

Selective checks state a narrower intent:

- `TimestampsEqual` compares only the ordered instants.
- `ValuesEqual` compares only the ordered values by position and accepts the same tolerances.
- `CalendarEqual` compares only the retained calendar ID, rule version and whether the API's zone type
  can supply the rules. It does not read observations.

```csharp
var reference = TimeSeries<int>.Create(Granularity.Hour);
var computed = TimeSeries<int>.Create(Granularity.Hour,
    timeZone: TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"));
reference[start] = 100;
reference[start.AddHours(1)] = 0;
computed[start] = 101;
computed[start.AddHours(1)] = 0;

// The observations match within 1% even though the calendars differ.
TimeSeriesAssert.Equal(reference, computed, absoluteTolerance: 0, relativeTolerance: 0.01);
TimeSeriesAssert.TimestampsEqual(reference, computed);
try
{
    TimeSeriesAssert.CalendarEqual(reference, computed);
    throw new InvalidOperationException("Expected a calendar mismatch.");
}
catch (TimeSeriesAssertionException failure)
{
    Console.WriteLine(failure.Message);
}
```

`NodaTimeSeriesAssert` provides the same comparisons for `Instant` timestamps.

## Gaps, continuity and completeness

A gap is a maximal run of consecutive missing expected slots. A stored zero is present, and a value
change never counts as absence. Two kinds of check answer different questions:

- **Internal continuity** (`HasNoGaps`, `HasGaps`, `HasGapCount`, `HasMissingObservationCount`) looks
  only from the first through the last present observation. Empty and single-observation series have
  no internal gaps, so a truncated series can still pass.
- **Completeness over a window** (`IsCompleteBetween`) requires every expected slot in an aligned,
  nonempty half-open window, including the leading and trailing slots. `HasGapBetween` requires every
  slot in its window to be missing, and `HasSameGapsAs` compares the missing slots of two series over
  the same window while ignoring their values. Observations outside a window are ignored.

```csharp
using Aion;
using Aion.Assertions;

var dayStart = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);
var meter = TimeSeries<int>.Create(Granularity.Hour);
meter[dayStart] = 0;
meter[dayStart.AddHours(3)] = 7;
meter[dayStart.AddHours(5)] = 0;

TimeSeriesAssert.HasGapCount(meter, expectedCount: 2);
TimeSeriesAssert.HasMissingObservationCount(meter, expectedCount: 3);
TimeSeriesAssert.HasGapBetween(meter, dayStart.AddHours(1), dayStart.AddHours(3));

var copy = TimeSeries<int>.Create(Granularity.Hour, TimeSeriesProfile.MemoryEfficient);
copy[dayStart] = 10;
copy[dayStart.AddHours(3)] = 70;
copy[dayStart.AddHours(5)] = 10;
TimeSeriesAssert.HasSameGapsAs(meter, copy, dayStart, dayStart.AddHours(6));

var shift = TimeSeries<int>.Create(Granularity.Hour);
shift.SetSegment(dayStart.AddHours(1), dayStart.AddHours(4), value: 1);
TimeSeriesAssert.HasNoGaps(shift);
TimeSeriesAssert.IsCompleteBetween(shift, dayStart.AddHours(1), dayStart.AddHours(4));
// IsCompleteBetween(shift, dayStart, dayStart.AddHours(5)) fails: the first and last hours are missing.
```

Slots follow Aion's grid rules. Through the hour they advance on elapsed UTC time, so a Europe/Berlin
day has 23 hourly or 92 quarter-hour slots on 29 March 2026 and 25 or 100 on 25 October 2026. From
half-days onward they follow the series calendar, so local days, months and leap days use their actual
boundaries. Both instants of a repeated local hour are separate slots. Failures report expected and
actual counts, the window, the first missing interval or conflicting slot, and the calendar. Invalid
windows, negative counts and unaligned timestamps throw argument exceptions.

An irregular series has no grid of its own. Pass an explicit, strictly increasing grid to `IsComplete`,
`HasGapCount`, `HasMissingObservationCount` or `HasSameGapsAs`. Observations at other instants do not
fill a missing expected timestamp. A bounded stepwise series keeps its inclusive limits: one covering
`a` through `b` is complete over `[a, next slot after b)`.

## Fluent assertions

Import `Aion.Assertions` for native `Should()` or `Aion.NodaTime.Assertions` for NodaTime `Should()`. Both
support concrete and read-only series, and both imports can be used alongside `FluentAssertions`.
Each check delegates to the corresponding static method. `And` continues on the same series.
Fluent failures retain the static diagnostic text and accumulate in a FluentAssertions
`AssertionScope`; invalid arguments and other exceptions still propagate.

```csharp
TimeSeriesAssert.Equal(expected, actual, tolerance: 0.05);
TimeSeriesAssert.IsCompleteBetween(actual, start, start.AddHours(3));

actual.Should()
    .HaveGranularity(Granularity.Hour)
    .And.HaveCount(3)
    .And.ContainValueAt(start.AddHours(2), expectedValue: 5.0, tolerance: 0.05)
    .And.BeEquivalentTo(expected, tolerance: 0.05)
    .And.BeCompleteBetween(start, start.AddHours(3));
```

The method names below apply to both timestamp APIs. The fluent receiver is the **actual** series;
pass the reference series as `expected`. For relative-only comparison, set `absoluteTolerance` to zero.

| Check | Static | Fluent |
| --- | --- | --- |
| Count, emptiness, granularity | `HasCount`, `IsEmpty`, `HasGranularity` | `HaveCount`, `BeEmpty`, `HaveGranularity` |
| Present bounds | `HasMinDate`, `HasMaxDate`, `HasDateRange` | `HaveMinDate`, `HaveMaxDate`, `HaveDateRange` |
| Observation | `ValueAt`, `ValueAtCloseTo`, `HasNoValueAt` | `ContainValueAt` (exact or with tolerance), `HaveNoValueAt` |
| Values in range or above threshold | `AllValuesInRange`, `AllValuesGreaterThan` | `OnlyContainValuesInRange`, `HaveAllValuesGreaterThan` |
| Positivity and finiteness | `AllValuesPositive`, `AllValuesFinite` | `HaveAllValuesPositive`, `HaveAllValuesFinite` |
| Monotonicity | `IsNondecreasing`, `IsNonincreasing` | `BeNondecreasing`, `BeNonincreasing` |
| Summary statistics | `SumCloseTo`, `MinCloseTo`, `MaxCloseTo`, `MeanCloseTo` | `HaveSumCloseTo`, `HaveMinCloseTo`, `HaveMaxCloseTo`, `HaveMeanCloseTo` |
| Bounded change points | `HasChangePointCount` | `HaveChangePointCount` |
| Full comparison | `Equal` | `BeEquivalentTo` (exact or with tolerances); `BeStructurallyEquivalentTo` is an alias for the absolute-tolerance overload |
| Selective comparison | `TimestampsEqual`, `ValuesEqual`, `CalendarEqual` | `HaveSameTimestampsAs`, `HaveSameValuesAs`, `HaveSameCalendarAs` |
| Internal continuity | `HasNoGaps`, `HasGaps` | `HaveNoGaps`, `HaveGaps` |
| Runs of missing slots, or individual missing slots | `HasGapCount`, `HasMissingObservationCount` | `HaveGapCount`, `HaveMissingObservationCount` |
| Missing window or matching gap pattern | `HasGapBetween`, `HasSameGapsAs` | `HaveGapBetween`, `HaveSameGapsAs` |
| Complete window or explicit grid | `IsCompleteBetween`, `IsComplete` | `BeCompleteBetween`, `BeComplete` |

## NodaTime instants

Use `Instant` even when two observations share a wall-clock time. The ISO UTC timestamp in a failure
identifies the exact observation.

```csharp
using Aion.NodaTime;
using Aion.NodaTime.Assertions;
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
NodaTimeSeriesAssert.HasNoGaps(readings);
NodaTimeSeriesAssert.IsCompleteBetween(readings, first, second + Duration.FromHours(1));

readings.Should().ContainValueAt(second, 7)
    .And.BeCompleteBetween(first, second + Duration.FromHours(1));

// Equal compares instants and values; CalendarEqual compares the zone metadata.
var utcReadings = NodaTimeSeries<int>.Create(Granularity.Hour);
utcReadings[first] = 0;
utcReadings[second] = 7;
NodaTimeSeriesAssert.Equal(utcReadings, readings);
NodaTimeSeriesAssert.CalendarEqual(zoned, readings);
```

`NodaTimeSeriesAssert` provides the same gap, continuity and completeness checks with `Instant`
windows and expected grids. Sub-tick instants are rejected.
