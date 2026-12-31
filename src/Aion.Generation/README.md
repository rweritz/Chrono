# Aion.Generation

Generate deterministic Aion time series without an assertion library. Use `TimeSeriesGenerator` to select a pattern, or `AionTimeSeriesGenerator.For<T>()` to configure the series and select a pattern in one chain.

```bash
dotnet add package Aion.Generation
```

```csharp
using Aion;
using Aion.Generation;

var baseline = TimeSeriesGenerator.LinearTrend<int>(Granularity.Hour)
    .WithStart(DateTimeOffset.UnixEpoch).WithCount(3).WithInitialValue(10);
var scenario = baseline.WithStep(5);
var generated = scenario.Build(); // 10, 15, 20
```

Configuration methods return independent builders. Capture their return values; calls no longer mutate the receiver. Each build starts from the configured seed and returns a new mutable series. Builders snapshot input arrays and retain the original built-in configurations when composed.

For local windows with `DateOnly` and `TimeZoneInfo`, use `TimeSeriesGenerator.For<T>()`. For exact timestamps, use `Irregular<T>` with ordered `DateTimeOffset` values. `BoundedStepwise` fills an inclusive regular interval from an initial value and aligned changes without gaps.

If you used the generators in an earlier source checkout, change their import from `Aion.Testing` to `Aion.Generation` for both entry points. Add `Aion.Testing` separately if your project also uses the assertion helpers.
