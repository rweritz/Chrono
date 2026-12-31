# Aggregation

The `TimeSeriesAggregation` static class rolls up time series data from a finer grid to a coarser one. For example, it can aggregate 5-minute readings into hourly sums or daily data into monthly averages.

## Quick Example

```csharp
var series = TimeSeries<int>.Create(Granularity.FiveMinutes);
var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);

// 12 five-minute data points (one hour of data)
for (int i = 0; i < 12; i++)
    series[start.AddMinutes(5 * i)] = i + 1;

// Aggregate to hourly
var hourlySum = TimeSeriesAggregation.Sum(series, Granularity.Hour);
var hourlyAvg = TimeSeriesAggregation.Average(series, Granularity.Hour);
var hourlyCnt = TimeSeriesAggregation.Count(series, Granularity.Hour);

Console.WriteLine(hourlySum[start]);  // 78  (1+2+...+12)
Console.WriteLine(hourlyAvg[start]);  // 6   (78/12, integer division)
Console.WriteLine(hourlyCnt[start]);  // 12
```

## Local calendars and reusable plans

A UTC offset identifies an instant. A named zone also supplies the rules for the next boundary. For example, Berlin's clocks advance on March 29, 2026.

```csharp
var berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
var readings = TimeSeries<decimal>.Create(Granularity.Hour, timeZone: berlin);
var first = new DateTimeOffset(2026, 3, 28, 23, 0, 0, TimeSpan.Zero);
readings.SetSegment(first, first.AddHours(23), 1m);
var daily = readings.Sum(Granularity.Day);
var local = daily.GetZonedPoints().Single(); // 2026-03-29 00:00 +01:00
var utc = daily.GetUtcPoints().Single();     // 2026-03-28 23:00 +00:00
Console.WriteLine(daily.GetValues().Single()); // 23

var plan = readings.CreateAggregationPlan(targetGranularity: Granularity.Day);
Console.WriteLine(plan.SourceGranularity); // Hour
Console.WriteLine(plan.TargetGranularity); // Day
var counts = readings.Count(plan);
var means = readings.Average(plan);
var monthly = daily.Sum(Granularity.Month);
```

For readings created without a zone, `readings.Sum(Granularity.Day, berlin)` gives the same local result and leaves the input in UTC. Reading either projection preserves the calendar for the monthly roll-up.

A plan is immutable. Reuse it across profiles, numeric types, custom aggregators and independently read series with the same `Granularity`, source calendar rules and inclusive `MinDate` and `MaxDate`. Empty plans require empty inputs. Values and gaps may change inside the window. Build another plan when an endpoint moves. A plan captures no values or observation indices. The caller must synchronize writes to a series or its live views.

| Target | Boundary |
| --- | --- |
| Five minutes through one hour | Elapsed UTC grid, preserving both occurrences of a repeated hour |
| Half-day | Local midnight and noon |
| Day and week | Local midnight, Monday for weeks |
| Month, quarter, half-year and year | Local start of the corresponding calendar interval |

Buckets include their start and exclude the next boundary. An ambiguous boundary uses its first occurrence. A missing boundary advances to the first valid instant. A skipped date contributes no bucket. Partial buckets are included and empty buckets are omitted. Each observation has equal weight. Gaps contribute nothing.

New series use UTC by default. In the preview, selecting a UTC-equivalent zone uses the same canonical grid and profile storage as selecting no zone when creating a series. For roll-ups, omitting the target zone inherits the input calendar. An explicit UTC target still cannot replace non-UTC rules, and a UTC daily roll-up cannot be rebucketed into another zone.

A non-UTC result retains its provider, `CalendarId` and, when available, `CalendarVersion`. Calendar results store actual UTC boundary instants in sorted order. Reads, writes, segments and runs use the retained calendar. A strict daily lookup needs the instant of local day start. `GranularityGrid` describes canonical UTC grids only.

Use a common provider and rule set for arithmetic or planned reuse. A zone name alone cannot establish compatibility. The native provider compares `TimeZoneInfo.HasSameRules`. The [NodaTime companion](nodatime.md) compares the retained `DateTimeZone` instances and their offset rules across the supported range. Views and snapshots keep the original provider. To change rules or split a calendar bucket, aggregate the original readings again. This also applies to moving a UTC daily total into a different zone. For example, daily totals can roll up to months in their retained calendar, while weeks may span two months. Summing daily averages does not compute a monthly average.

## Aggregation Functions

Five built-in aggregation kinds are available, each with a convenience method:

| Method | Description | Output Type |
|---|---|---|
| `TimeSeriesAggregation.Sum(source, targetGranularity)` | Sum of all values in each bucket | Same as input |
| `TimeSeriesAggregation.Average(source, targetGranularity)` | Arithmetic mean of values in each bucket | Same as input |
| `TimeSeriesAggregation.Min(source, targetGranularity)` | Minimum value in each bucket | Same as input |
| `TimeSeriesAggregation.Max(source, targetGranularity)` | Maximum value in each bucket | Same as input |
| `TimeSeriesAggregation.Count(source, targetGranularity)` | Number of present observations in each bucket | `int` |

### Min and Max

`Min` and `Max` require the additional `IMinMaxValue<T>` constraint. All built-in numeric types (`int`, `double`, `decimal`, etc.) satisfy this:

```csharp
var series = TimeSeries<decimal>.Create(Granularity.FiveMinutes);
var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);

for (int i = 0; i < 12; i++)
    series[start.AddMinutes(5 * i)] = i + 0.5m;

var max = TimeSeriesAggregation.Max(series, Granularity.Hour);
Console.WriteLine(max[start]); // 11.5
```

## Custom Aggregators

Implement [IAggregator](xref:Aion.IAggregator%602) and pass it to [TimeSeriesAggregation](xref:Aion.TimeSeriesAggregation). Each bucket starts with a reset. Add receives each present value in time order and Complete produces one result.

### Example of a weighted sum

```csharp
var source = TimeSeries<double>.Create(Granularity.FiveMinutes);
source[DateTimeOffset.UnixEpoch] = 2;
source[DateTimeOffset.UnixEpoch.AddMinutes(5)] = 3;
var result = TimeSeriesAggregation.Aggregate<double, double, WeightedSumAggregator>(
    source, Granularity.Hour);
Console.WriteLine(result[DateTimeOffset.UnixEpoch]); // 8

public struct WeightedSumAggregator : IAggregator<double, double>
{
    private double _sum;
    private int _position;

    public void Reset() { _sum = 0; _position = 0; }

    public void Add(double value)
    {
        _position++;
        _sum += value * _position;  // weight increases with position
    }

    public double Complete(int count) => _sum;
}
```

## Built-in Aggregator Structs

The library provides these aggregator structs (all are value types for zero-allocation usage):

| Struct | TIn → TOut | Behavior |
|---|---|---|
| `SumAggregator<T>` | T → T | Running sum |
| `AverageAggregator<T>` | T → T | Sum / count |
| `MinAggregator<T>` | T → T | Tracks minimum (requires `IMinMaxValue<T>`) |
| `MaxAggregator<T>` | T → T | Tracks maximum (requires `IMinMaxValue<T>`) |
| `CountAggregator<T>` | T → int | Counts entries |

## Aggregation Strategies

The library automatically selects the best strategy based on the source and target periods:

### Fixed-to-Fixed Aggregation

When both source and target are fixed-length periods and the target is an exact multiple of the source (e.g., 5 minutes → 1 hour = 12× multiple), aggregation uses direct slot arithmetic. No `DateTimeOffset` objects are created during the inner loop — this is the fastest path.

```csharp
// 5 min → 1 hour (fixed-to-fixed, factor = 12)
var fiveMinSeries = TimeSeries<double>.Create(Granularity.FiveMinutes);
fiveMinSeries[DateTimeOffset.UnixEpoch] = 7;
var hourly = TimeSeriesAggregation.Sum(fiveMinSeries, Granularity.Hour);

// 1 hour → 1 day (fixed-to-fixed, factor = 24)
var daily = TimeSeriesAggregation.Sum(hourly, Granularity.Day);
```

Weeks begin at Monday 00:00 UTC. For example, a daily observation on Thursday, January 4, 2024 contributes to the week starting January 1. A partial week keeps its Monday timestamp, and empty weeks remain absent.

### Calendar Aggregation

For calendar grids with an integral ratio, such as month to year, slot series group by the number of source months in each target bucket.

When aggregating a fixed-length period into a calendar period (e.g., hourly → monthly), the library iterates over the source and floors each timestamp to its calendar bucket:

```csharp
// Hour → Month (requires calendar flooring)
var hourlySeries = TimeSeries<double>.Create(Granularity.Hour);
hourlySeries[DateTimeOffset.UnixEpoch] = 7;
var monthly = TimeSeriesAggregation.Sum(hourlySeries, Granularity.Month);
```

### Gaps, repeated values and irregular observations

Every present observation contributes once. A filled day of 24 hourly values of 5 gives a count of 24, a sum of 120 and an average of 5. Removing an hour reduces the count to 23 and sum to 115. Compression preserves the order of values passed to sums, averages and custom aggregators.

Regular inputs retain their profile. For irregular inputs the target uses `Balanced` to avoid reserving an entire window between distant observations. All results use strict alignment. `Granularity.NonStandard` cannot be a target because it has no bucket boundaries.

```csharp
var events = TimeSeries<double>.CreateIrregular();
events[DateTimeOffset.UnixEpoch.AddSeconds(17)] = 3;
var hourly = events.Sum(Granularity.Hour);
```

### Explicit resampling

`source.Resample(targetGranularity)` floors each timestamp to its target bucket. Empty buckets remain absent. A second observation in a bucket throws `InvalidOperationException`. Choose an aggregation function when multiple values can land together.

## Empty Series

Aggregating an empty series returns a new empty series of the target period:

```csharp
var empty = TimeSeries<double>.Create(Granularity.FiveMinutes);
var result = TimeSeriesAggregation.Sum(empty, Granularity.Hour);
Console.WriteLine(result.Count); // 0
```

## Handling Gaps

Aggregation only produces output buckets that contain at least one source data point. If a bucket has no source values (e.g., an hour with no 5-minute readings), it is simply absent from the result:

```csharp
var series = TimeSeries<int>.Create(Granularity.FiveMinutes);
var hour0 = DateTimeOffset.UnixEpoch;
var hour2 = hour0.AddHours(2);
series[hour0.AddMinutes(0)] = 1;
series[hour0.AddMinutes(5)] = 2;
// hour1 has no data
series[hour2.AddMinutes(0)] = 10;

var hourly = TimeSeriesAggregation.Sum(series, Granularity.Hour);
// hourly has 2 entries: hour0=3, hour2=10
// hour1 is not present
```
