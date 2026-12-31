# Aion.NodaTime

Use NodaTime instants and time zones with Aion's .NET 10 numeric series. Install `Aion.NodaTime` to bring in the matching native library and NodaTime.

```csharp
using Aion;
using Aion.NodaTime;
using NodaTime;

var berlin = DateTimeZoneProviders.Tzdb["Europe/Berlin"];
var start = berlin.AtStartOfDay(new LocalDate(2026, 3, 29)).ToInstant();
var end = berlin.AtStartOfDay(new LocalDate(2026, 3, 30)).ToInstant();

var readings = NodaTimeSeries<decimal>.Create(Granularity.Hour, timeZone: berlin);
readings.SetSegment(start, end, 1m);
var plan = readings.CreateAggregationPlan(Granularity.Day);
var daily = readings.Sum(plan);
var point = daily.GetZonedPoints().Single();
Console.WriteLine(point.Timestamp); // 2026-03-29T00:00:00 Europe/Berlin (+01)
Console.WriteLine(daily.GetValues().Single()); // 23
Console.WriteLine(readings.Count(plan)[start]); // 23
var monthly = daily.Sum(Granularity.Month); // Inherits Berlin rules

var nativeView = readings.AsDateTimeOffsetSeries();
var snapshot = nativeView.ToNodaTimeSeries();
readings.Remove(start);
Console.WriteLine(readings.IsContiguous); // True, the remaining hours are adjacent
Console.WriteLine(readings.HasCompleteCoverage(start, end)); // False, the first hour is missing
Console.WriteLine(nativeView.Count); // 22
Console.WriteLine(snapshot.Count);   // 23
```

Pass `timeZone:` to either factory. `TimeZone` defaults to `DateTimeZone.Utc`. Bounds, runs, lookups, change-points and `GetUtcPoints()` use `Instant`. Each `GetZonedPoints()` reading carries a `ZonedDateTime` and a value. Both point readers and `GetValues()` are lazy. In the preview, a series is not enumerable itself, so `foreach` must name one of the readers.

**Time zone after conversion (preview).** `CalendarId` always names the series time zone and is never null. `TimeZone` returns the typed rules only when they belong to the API in use. For non-UTC series, views and copies in the other API expose a null `TimeZone`: a converted zone or a zone with the same name in the other provider can disagree with the rules Aion uses, so Aion does not supply one. They retain the original provider, rules, `CalendarId` and `CalendarVersion`, and writes, roll-ups, coverage checks and zoned points keep using those rules. Native `GetZonedPoints()` uses the retained offset where representable. Use `GetUtcPoints()` for UTC or for historical offsets with seconds. In the other direction, each NodaTime zoned point uses a fixed-offset zone computed from the original `TimeZoneInfo` at that instant. Returning to the original API restores the typed zone.

In the preview, UTC is canonical: omitting the zone or passing an equivalent zone such as `Etc/UTC` gives `CalendarId == "UTC"` and no rule version. Both views and copies report `DateTimeZone.Utc` in NodaTime and `TimeZoneInfo.Utc` in the native API.

All storage profiles use the same tick precision as .NET. Instants outside UTC years 1 through 9999 or containing fractions of a 100-nanosecond tick are rejected before any flooring. Regular series require aligned inputs. Use `instant.FloorTo(Granularity.Hour)` to select the preceding or current UTC hour. `CreateIrregular()` accepts exact instants without a grid.

Coverage inspection requires a regular grid. Use `IsContiguous` for the observed range and `HasCompleteCoverage(start, end)` for a specific half-open interval. `GetGaps()` returns missing intervals between observations as pairs of instants. `GetChangePoints()` returns the first observation of each run.

Sub-day periods through the hour use elapsed UTC time. Half-days and longer periods follow the selected local calendar. A repeated boundary starts at the earlier occurrence. A missing boundary advances to the first valid instant. Skipped dates produce no bucket. Daily results keep their original zone rules and expose `CalendarId` and, for the bundled TZDB provider, `CalendarVersion`.

Use `NodaTimeSeriesGenerator` for repeatable observations. It offers the same patterns and options as `TimeSeriesGenerator` in `Aion`, and the same configuration produces the same values. The result keeps the supplied zone and its rules. Builders are immutable, so capture the value each configuration call returns.

```csharp
var generated = NodaTimeSeriesGenerator.Constant(Granularity.Hour, 1)
    .WithTimeZone(berlin)
    .DuringLocalDay(new LocalDate(2026, 10, 25))
    .Build();
Console.WriteLine(generated.Count); // 25, with both instants of 02:00
```

Use `AsNodaTimeSeries()` and `AsDateTimeOffsetSeries()` for constant-time live views of Aion storage. Read-only receivers return read-only views. The owner and views have the same synchronization requirements. Use `ToNodaTimeSeries()` and `ToDateTimeOffsetSeries()` for independent copies. A third-party read contract can be copied if it supplies ordered, aligned observations. For zoned data it must supply the typed zone with rules matching its calendar. An identifier alone cannot reconstruct those rules.

## Application metadata (preview)

Call `WithMetadata` on any `IReadOnlyNodaTimeSeries<T>` to attach application properties without copying observations. The resulting `NodaTimeSeries<T, TMetadata>` is a live read-only view: reads, including `GetZonedPoints()`, use its source and calendar, and `Data` returns the source itself.

```csharp
var labeled = readings.WithMetadata(new { DeviceId = "Plant A/42", Unit = "kW" });
readings[start] = 2m;
Console.WriteLine($"{labeled[start]} {labeled.Metadata.Unit}"); // 2 kW
```

Arithmetic between views with matching numeric and metadata types, granularities and calendars returns a plain `NodaTimeSeries<T>` at timestamps present in both inputs. Custom sources must be unzoned and return observations from `GetUtcPoints()` in timestamp order. Converting a labeled view drops its metadata. `AsDateTimeOffsetSeries()` shares Aion storage and stays read-only; `ToDateTimeOffsetSeries()` makes an independent copy. Use the copy method for custom sources that meet the copy requirements above.

## UTC grid helpers (preview)

Use `FloorTo` to find the start of the containing UTC slot, `InstantExtensions.IsAligned` to check a boundary, and `InstantExtensions.AddIntervals` to move from an aligned instant. These helpers ignore local calendars. They reject instants outside UTC years 1 through 9999 or containing fractions of a 100-nanosecond tick.

```csharp
var march = Instant.FromUtc(2026, 3, 15, 12, 0).FloorTo(Granularity.Month);
Console.WriteLine(InstantExtensions.IsAligned(march, Granularity.Month)); // True
var february = InstantExtensions.AddIntervals(march, Granularity.Month, count: -1);
Console.WriteLine(february); // 2026-02-01T00:00:00Z
```
