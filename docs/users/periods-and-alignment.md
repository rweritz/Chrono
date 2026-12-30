# Periods & Alignment

Read `series.Granularity` to identify the observation grid in both timestamp APIs. The granularity controls how timestamps are validated, how slot indices are computed, and how aggregation buckets are formed.

See the [Granularity reference](xref:Aion.Granularity) for the complete list.

The tables below describe the default UTC grid. Supply `timeZone:` to a factory or bounded constructor to use the [local calendar](aggregation.md#local-calendars-and-reusable-plans) from half-days onward. Local grids require strict alignment and reject `AlignMode.Truncate`. A Berlin daily series accepts both 2026-03-28 23:00Z and 2026-03-29 22:00Z as consecutive starts. Advance by local calendar boundaries instead of adding 24 hours.

Through the hour, alignment and truncation always use elapsed UTC time. Even with a fractional offset, hourly slots start on the UTC hour.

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

Without an explicit zone, every standard period uses the same canonical UTC grid across all profiles. Alignment is determined by the represented UTC instant, so a timestamp with a non-zero offset is accepted when its UTC instant lies on the grid. Use `GetUtcPoints()` for an explicit UTC projection.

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

Pass `new TimeSeriesOptions { AlignMode = AlignMode.Truncate }` to `Create` to floor point inputs and both segment boundaries. The default `AlignMode.Strict` rejects off-grid inputs. A segment must still have a positive width after truncation.

`TimeSeries<double>.CreateIrregular()` is equivalent to `TimeSeries<double>.Create(Granularity.NonStandard)`. It preserves exact UTC ticks. Truncation requires a grid and is rejected for irregular data.

Use `GranularityGrid.IsAligned`, `GranularityGrid.FloorToBucket` and `GranularityGrid.AddIntervals` to check boundaries and advance timestamps on canonical UTC grids.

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

For fixed-length periods, truncation uses the same UTC anchor and duration as slot validation. Weekly flooring therefore always returns Monday at 00:00 UTC, including for dates before the 1970 anchor.
