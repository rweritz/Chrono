# Periods & Alignment

Read `series.Granularity` to identify the observation grid in both timestamp APIs. The granularity controls how timestamps are validated, how slot indices are computed, and how aggregation buckets are formed.

See the [Granularity reference](xref:Aion.Granularity) for the complete list.

The tables below describe the default UTC grid. Supply `timeZone:` to a factory to use the [local calendar](aggregation.md#local-calendars-and-reusable-plans) from half-days onward. A Berlin daily series accepts both 2026-03-28 23:00Z and 2026-03-29 22:00Z as consecutive starts. Advance by local calendar boundaries instead of adding 24 hours.

Through the hour, alignment always uses elapsed UTC time. Even with a fractional offset, hourly slots start on the UTC hour.

## Fixed vs Calendar Periods

Periods fall into two categories based on whether they have a constant number of ticks:

### Fixed-Length Periods

These periods have a constant duration in ticks and support O(1) slot indexing:

| Period | Duration |
|---|---|
| `FiveMinutes` | 5 minutes |
| `QuaterHour` | 15 minutes |
| `HalfHour` | 30 minutes |
| `Hour` | 1 hour |
| `HalfDay` | 12 hours |
| `Day` | 24 hours |
| `Week` | 7 days |

`TimeSeries<T>` caches the fixed duration and UTC anchor for these periods.

### Calendar-Length Periods

These periods have variable durations (e.g., months have 28–31 days) and are handled via calendar bucket flooring:

| Period | Bucket Start |
|---|---|
| `Month` | 1st of the month, 00:00 UTC |
| `QuaterYear` | Jan 1, Apr 1, Jul 1, or Oct 1 |
| `HalfYear` | Jan 1 or Jul 1 |
| `Year` | Jan 1 |

All regular profiles support calendar periods as source grids and aggregation targets.

## Canonical UTC Alignment

In the preview, the default zone and any explicit zone with UTC rules use the same canonical UTC grid across all profiles. Alignment is determined by the represented UTC instant, so a timestamp with a non-zero offset is accepted when its UTC instant lies on the grid. Use `GetUtcPoints()` for an explicit UTC projection.

Fixed-length periods compute an **absolute slot index** using:

```
slot = (timestamp.UtcTicks - anchor) / stepTicks
```

Where `anchor` is the Unix epoch, except for `Week`, whose anchor is Monday, January 5, 1970 at 00:00 UTC. If the timestamp does not divide evenly, an `ArgumentException` is thrown. The resulting rules are:

| Period | Canonical UTC boundary |
|---|---|
| `FiveMinutes` | Minute divisible by 5, with seconds and smaller components zero |
| `QuaterHour` | Minute divisible by 15, with seconds and smaller components zero |
| `HalfHour` | Minute 0 or 30, with seconds and smaller components zero |
| `Hour` | Top of the UTC hour |
| `HalfDay` | 00:00 or 12:00 UTC |
| `Day` | 00:00 UTC |
| `Week` | Monday at 00:00 UTC |
| `Month` | First day of the month at 00:00 UTC |
| `QuaterYear` | January 1, April 1, July 1, or October 1 at 00:00 UTC |
| `HalfYear` | January 1 or July 1 at 00:00 UTC |
| `Year` | January 1 at 00:00 UTC |

This means timestamps must be exactly aligned to the period grid:

```csharp
var series = TimeSeries<double>.Create(Granularity.Hour);

// ✅ Aligned to the hour
series[new DateTimeOffset(2024, 1, 1, 12, 0, 0, TimeSpan.Zero)] = 1.0;

// ❌ Throws ArgumentException — 30 minutes doesn't align to hourly grid
series[new DateTimeOffset(2024, 1, 1, 12, 30, 0, TimeSpan.Zero)] = 2.0;
```

## Migrating to explicit flooring

The preview removes `AlignMode` from both timestamp packages. This is a source and binary break. Remove explicit `AlignMode.Strict` arguments, option initializers and mode properties from custom implementations. Upgrade the packages together and rebuild callers. Regular series require aligned timestamps for reads (including `TryGetValue`), writes, removals and both segment endpoints.

If you used `AlignMode.Truncate`, call `FloorTo` at each input where you want the containing UTC slot. It returns the latest boundary at or before the timestamp. A `DateTimeOffset` result has zero offset.

```csharp
using Aion;

var hourly = TimeSeries<double>.Create(Granularity.Hour);
var start = DateTimeOffset.UnixEpoch.AddHours(10).AddMinutes(37);
var end = start.AddHours(2);
hourly[start.FloorTo(Granularity.Hour)] = 42; // 10:00 UTC
var value = hourly[DateTimeOffset.UnixEpoch.AddHours(10)];
hourly.SetSegment(start.FloorTo(Granularity.Hour), end.FloorTo(Granularity.Hour), 7);
```

The example fills 10:00 and 11:00. The end is exclusive and must still follow the start after flooring. Assignments to the same slot overwrite earlier values. To combine several observations, retain their original timestamps and use [aggregation](aggregation.md).

For `Instant`, import `Aion.NodaTime` and use the same `timestamp.FloorTo(Granularity.Hour)` syntax. Aion rejects instants outside UTC years 1 through 9999 or containing fractional 100-nanosecond ticks before flooring. Both extensions always use UTC. For local calendar series, supply the actual local boundaries.

`TimeSeries<double>.CreateIrregular()` is equivalent to `TimeSeries<double>.Create(Granularity.NonStandard)`. It preserves exact UTC ticks. Calling `FloorTo(Granularity.NonStandard)` throws `NotSupportedException` because there is no grid.

Use `GranularityGrid.IsAligned` and `GranularityGrid.AddIntervals` for `DateTimeOffset`, or `InstantExtensions.IsAligned` and `InstantExtensions.AddIntervals` for [`Instant` in the preview](nodatime.md#utc-grid-helpers-preview). `AddIntervals` starts from an aligned timestamp and accepts negative counts. For calendar periods it moves between UTC calendar boundaries, not by a fixed duration. Neither API uses local calendar rules. `IsAligned` accepts any representable timestamp for `NonStandard`, but `AddIntervals` and `FloorTo` require a grid.

## Bucket Flooring for Aggregation

When aggregating into calendar periods, timestamps are floored to the start of their containing bucket:

```csharp
// A timestamp in the middle of March
var ts = new DateTimeOffset(2024, 3, 15, 14, 30, 0, TimeSpan.Zero);

// Floored to different calendar buckets:
// Month    → 2024-03-01T00:00:00Z
// Quarter  → 2024-01-01T00:00:00Z
// HalfYear → 2024-01-01T00:00:00Z
// Year     → 2024-01-01T00:00:00Z
```

For fixed-length periods, flooring uses the same UTC anchor and duration as slot validation. Weekly flooring therefore always returns Monday at 00:00 UTC, including for dates before the 1970 anchor.
