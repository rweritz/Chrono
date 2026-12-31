# Aion.Testing

Aion.Testing checks observations using `TimeSeriesAssert` or FluentAssertions-style `series.Should()` calls. It does not depend on a generator. For deterministic fixtures, add `Aion.Generation` separately.

```bash
dotnet add package Aion.Testing
```

```csharp
using Aion;
using Aion.Testing;

var start = DateTimeOffset.UnixEpoch;
var series = TimeSeries<int>.Create(Granularity.Hour);
series.SetSegment(start, start.AddHours(3), value: 5);

TimeSeriesAssert.HasCount(series, 3);
series.Should().HaveGranularity(Granularity.Hour).And.HaveNoGaps();
```

Static assertions throw `TimeSeriesAssertionException` on failure. Import `Aion.Testing` for the time-series-specific `Should` extensions.
