# Chrono.TimeSeries.NodaTime

Use NodaTime instants and time zones with Chrono's .NET 10 numeric series. Install `Chrono.TimeSeries.NodaTime` to bring in the matching native library and NodaTime.

```csharp
using Chrono.TimeSeries;
using Chrono.TimeSeries.NodaTime;
using NodaTime;

var berlin = DateTimeZoneProviders.Tzdb["Europe/Berlin"];
var start = berlin.AtStartOfDay(new LocalDate(2026, 3, 29)).ToInstant();
var end = berlin.AtStartOfDay(new LocalDate(2026, 3, 30)).ToInstant();

var readings = NodaTimeSeries<decimal>.Create(Granularity.Hour);
readings.SetSegment(start, end, 1m);
var plan = readings.CreateAggregationPlan(Granularity.Day, berlin);
var daily = readings.Sum(plan);
Console.WriteLine(daily[start]);           // 23
Console.WriteLine(readings.Count(plan)[start]); // 23
var monthly = daily.Sum(Granularity.Month); // Inherits Berlin rules

var nativeView = readings.AsDateTimeOffsetSeries();
var snapshot = nativeView.ToNodaTimeSeries();
readings.Remove(start);
Console.WriteLine(nativeView.Count); // 22
Console.WriteLine(snapshot.Count);   // 23
```

All storage profiles use the same tick precision as .NET. Instants outside UTC years 1 through 9999 or containing fractions of a 100-nanosecond tick are rejected even with truncating alignment. `CreateIrregular()` accepts exact instants without a grid. Use `NodaStepwiseTimeSeries<T>` for a nonempty inclusive range where every grid position has a value.

Sub-day periods through the hour use elapsed UTC time. Half-days and longer periods follow the selected local calendar. A repeated boundary starts at the earlier occurrence. A missing boundary advances to the first valid instant. Skipped dates produce no bucket. Daily results keep their original zone rules and expose `CalendarId` and, for the bundled TZDB provider, `CalendarVersion`.

Use `AsNodaTimeSeries()` and `AsDateTimeOffsetSeries()` for constant-time live views of Chrono storage. Read-only receivers return read-only views. The owner and views have the same synchronization requirements. Use `ToNodaTimeSeries()` and `ToDateTimeOffsetSeries()` for independent copies. A third-party read contract can be copied if it supplies ordered aligned observations on a canonical UTC grid or exact irregular instants. A zone identifier alone cannot reconstruct third-party calendar rules.
