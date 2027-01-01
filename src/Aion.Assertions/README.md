# Aion.Assertions

Aion.Assertions checks observations using `TimeSeriesAssert` or FluentAssertions-style `series.Should()` calls. For deterministic fixtures, use `TimeSeriesGenerator` from `Aion`, which this package already references.

Add the project from the preview checkout.

```bash
dotnet add reference path/to/Aion/src/Aion.Assertions/Aion.Assertions.csproj
```

```csharp
using Aion;
using Aion.Assertions;

var start = DateTimeOffset.UnixEpoch;
var series = TimeSeries<int>.Create(Granularity.Hour);
series.SetSegment(start, start.AddHours(3), value: 5);

TimeSeriesAssert.HasCount(series, 3);
series.Should().HaveGranularity(Granularity.Hour).And.HaveNoGaps();
```

Static assertions also accept `IReadOnlyTimeSeries<T>` and do not require a runner or assertion scope.
They throw `TimeSeriesAssertionException` for failed expectations and argument exceptions for invalid inputs.
`Equal` aligns observations by instant and supports exact, absolute and relative tolerances;
`TimestampsEqual`, `ValuesEqual` and `CalendarEqual` check one aspect each.
`HasNoGaps` checks continuity between the first and last observations; `IsCompleteBetween` also requires
the leading and trailing slots of a half-open window. Gap checks follow the series calendar from half-days onward.
Import `Aion.Assertions` for the time-series-specific `Should` extensions on concrete and read-only series.
Fluent checks delegate to the same static methods, preserving diagnostics inside FluentAssertions assertion scopes.
