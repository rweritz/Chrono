# Generate time-series observations (preview)

Use `TimeSeriesGenerator` in `Aion` for `DateTimeOffset` and `TimeZoneInfo`, or `NodaTimeSeriesGenerator` in `Aion.NodaTime` for `Instant`, `LocalDate` and `DateTimeZone`. Both offer the same patterns and options. The same configuration produces the same observations in either API. Both work without the assertion packages or FluentAssertions.

## Install from the preview checkout

The generators are not on NuGet yet. Add only the project for your timestamp API:

```bash
dotnet add reference path/to/Aion/src/Aion/Aion.csproj
# For NodaTime, use this reference instead:
dotnet add reference path/to/Aion/src/Aion.NodaTime/Aion.NodaTime.csproj
```

## Reuse a deterministic configuration

Use `TimeSeriesGenerator` to select constants, seeded random values, walks, trends, sampled step functions, seasonal waves (with optional noise), sawtooth ramps, or impulses. Each pattern's factory takes the granularity and the pattern's values, then returns the same type of builder for the schedule, seed, zone and profile. `TimeSeriesGenerator.For<T>()` starts with seeded random values, and any builder can switch pattern. Regular series default to the Performance profile; changing the profile does not change observations.

```csharp
using Aion;

var start = DateTimeOffset.UnixEpoch;
var trend = TimeSeriesGenerator.LinearTrend(Granularity.Hour, initialValue: 10m, step: 0.5m)
    .WithStart(start).WithCount(6);
var wave = TimeSeriesGenerator.Sawtooth(Granularity.Hour, amplitude: 2m, cycleLength: 4)
    .WithStart(start).WithCount(6);
var composite = TimeSeriesGenerator.Composite(trend, wave, (left, right) => left + right);
var scenario = TimeSeriesGenerator.Sparse(composite)
    .WithSeed(42).WithGapProbability(0.25).WithGap(start.AddHours(4), start.AddHours(5));
var original = scenario.Build();
var alternative = scenario.WithSeed(123).Build();
```

Each configuration call returns an independent builder. A build restarts seeded randomness and returns a new mutable series. Built-in builders snapshot step values, spikes, exact timestamp arrays and stepwise changes. Composition retains built-in configurations; it does not copy mutable state captured by a delegate or by a caller-implemented generator. Composite output contains only instants present in both inputs, using the left profile and zone. A gap removes an observation without changing later timestamps or their values. Zero is still an observation wherever it is present.

## Local calendar windows

A local day, month or year includes slots from the first valid local boundary through, but not including, the next boundary. UTC is the default. Through the hour, observations use elapsed UTC slots and include both instants of a repeated wall hour. If a window starts between grid slots, generation starts at the first slot on or after the boundary. From half-days onward the grid follows the selected calendar. Use a window instead of specifying a start or count.

```csharp
using Aion.NodaTime;
using NodaTime;

var berlin = DateTimeZoneProviders.Tzdb["Europe/Berlin"];
var fall = NodaTimeSeriesGenerator.Constant(Granularity.Hour, 0)
    .WithTimeZone(berlin).DuringLocalDay(new LocalDate(2026, 10, 25)).Build();
Console.WriteLine(fall.Count); // 25; GetZonedPoints shows two offsets at 02:00

var spring = TimeSeriesGenerator.For<int>(Granularity.Hour).Constant(0)
    .WithTimeZone(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"))
    .DuringLocalDay(new DateOnly(2026, 3, 29)).Build();
Console.WriteLine(spring.Count); // 23
```

`NodaTimeSeriesGenerator` retains the supplied zone rules. Zones equivalent to UTC normalize to `DateTimeZone.Utc`. Input `Instant` values must fit UTC years 1 through 9999 and have exact 100-nanosecond precision. Month and year overloads use ISO calendar dates.

## Exact instants and bounded stepwise values

Use `Irregular<T>` for strictly increasing exact timestamps instead of a start and count. Use `BoundedStepwise` for a nonempty regular interval: the initial value is stored at the start, changes must be aligned and strictly ordered after the start, and the end is inclusive. A change at the end applies to that final observation. Bounded generation does not allow gaps; it is distinct from `StepFunction`, which samples configured levels by index.

```csharp
var events = TimeSeriesGenerator.Irregular<int>(start.AddTicks(3), start.AddHours(2).AddTicks(7))
    .LinearTrend(0, 4).Build();
var tariff = TimeSeriesGenerator.BoundedStepwise(Granularity.Hour, start, start.AddHours(3),
    10m, (start.AddHours(2), 20m)).Build(); // 10, 10, 20, 20
```

## Migrate from the previous checkout

The generators have not shipped on NuGet, so only source consumers need these changes:

- Reference `Aion` or `Aion.NodaTime` instead of `Aion.Generation` or `Aion.NodaTime.Generation`, and remove the `using` lines for those two namespaces. Import `Aion.Assertions` or `Aion.NodaTime.Assertions` only if you also need [assertions](testing.md).
- Replace `AionTimeSeriesGenerator.For<T>()` with `TimeSeriesGenerator.For<T>()`.
- Replace `StartingAt(timestamp)` with `WithStart(timestamp)` in both builders.
- Pass pattern values to the factory: `LinearTrend<decimal>(Granularity.Hour).WithInitialValue(10m).WithStep(0.5m)` becomes `LinearTrend(Granularity.Hour, 10m, 0.5m)`. The builders for individual patterns are gone.
- Capture each configuration method's returned builder: replace `builder.WithSeed(42);` with `builder = builder.WithSeed(42);`.
