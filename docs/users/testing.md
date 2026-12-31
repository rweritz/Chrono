# Testing Aion code

`Aion.Testing` checks existing series using `TimeSeriesAssert` or FluentAssertions-style `series.Should()`. It does not install generators. For deterministic fixtures, add the separate [generation package](generation.md).

## Install from the preview checkout

```bash
dotnet add reference path/to/Aion/src/Aion.Testing/Aion.Testing.csproj
```

## Static assertions

`TimeSeriesAssert` throws `TimeSeriesAssertionException` when a check fails.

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
```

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
