# Aion.NodaTime.Testing

`NodaTimeSeriesAssert` checks concrete and read-only Aion series using `Instant` timestamps.
It needs no test runner, assertion scope or generator. This package is available from the preview checkout:

```bash
dotnet add reference path/to/Aion/src/Aion.NodaTime.Testing/Aion.NodaTime.Testing.csproj
```

```csharp
using Aion;
using Aion.NodaTime;
using Aion.NodaTime.Testing;
using NodaTime;

var first = Instant.FromUtc(2026, 10, 25, 0, 0);
var second = first + Duration.FromHours(1);
var zone = DateTimeZoneProviders.Tzdb["Europe/Berlin"];
var readings = NodaTimeSeries<int>.Create(Granularity.Hour, timeZone: zone);
readings[first] = 0;
readings[second] = 7;

NodaTimeSeriesAssert.ValueAt(readings, first, 0);
NodaTimeSeriesAssert.ValueAt(readings, second, 7);
NodaTimeSeriesAssert.HasNoValueAt(readings, second + Duration.FromHours(1));
NodaTimeSeriesAssert.IsNondecreasing(readings);
```

The two readings share a local clock hour but have different instants. Gap checks such as `HasNoGaps`,
`HasGapCount` and `IsCompleteBetween` treat them as two separate slots. `Equal` aligns observations by
instant with exact, absolute or relative tolerances; `TimestampsEqual`, `ValuesEqual` and
`CalendarEqual` check one aspect each. Failed expectations throw
`Aion.Testing.TimeSeriesAssertionException`; invalid arguments produce argument exceptions.
The dependency on `Aion.Testing` retains FluentAssertions transitively, but the static API does not use it.
