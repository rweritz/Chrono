# Testing Chrono Code

Chrono.Testing helps you generate repeatable series and check observations using `TimeSeriesAssert` or FluentAssertions-style `series.Should()` calls.

## Install

```bash
dotnet add reference path/to/Chrono/src/Chrono.Testing/Chrono.Testing.csproj
```

Import both namespaces in your tests.

```csharp
using Chrono.TimeSeries;
using Chrono.Testing;
```

## Generate deterministic data

Use `TimeSeriesGenerator` to generate constants, random walks, trends, step functions, seasonal waves, sawtooth waves, and impulses.

```csharp
var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);

var series = TimeSeriesGenerator
    .RandomWalk<double>(Granularity.Hour)
    .WithStart(start)
    .WithCount(4)
    .WithSeed(123)
    .WithInitialValue(10.0)
    .WithVolatility(0.25)
    .WithProfile(TimeSeriesProfile.Balanced)
    .Build();
```

Builders return `TimeSeries<T>`. Standard periods default to `TimeSeriesProfile.Performance`. Use `.WithProfile(...)` to select `Balanced` or `MemoryEfficient`. A `Granularity.NonStandard` fixture uses irregular storage and keeps the supplied start timestamp.

For one-off fixtures, `ChronoTimeSeriesGenerator.For<T>()` lets you configure the period, start, count, seed, profile and value pattern in one chain.

## Reproduce sparse gaps

Sparse generation removes observations, so their timestamps have no value. The same seed and probability produce the same gap pattern.

```csharp
var gapped = TimeSeriesGenerator
    .Sparse(TimeSeriesGenerator
        .LinearTrend<double>(Granularity.Hour)
        .WithStart(start)
        .WithCount(8)
        .WithInitialValue(10.0)
        .WithStep(0.5))
    .WithSeed(42)
    .WithGapProbability(0.25)
    .Build();
```

## Compose waveforms

Reusable `TimeSeriesGenerator` builders can be composed. This example adds a sawtooth waveform to a baseline trend, then applies deterministic sparse gaps.

```csharp
var baseline = TimeSeriesGenerator
    .LinearTrend<double>(Granularity.Hour)
    .WithStart(start)
    .WithCount(5)
    .WithInitialValue(10.0)
    .WithStep(0.5);

var waveform = TimeSeriesGenerator
    .Sawtooth<double>(Granularity.Hour)
    .WithStart(start)
    .WithCount(5)
    .WithBaseline(0.0)
    .WithAmplitude(2.0)
    .WithCycleLength(4);

var composite = TimeSeriesGenerator
    .Sparse(TimeSeriesGenerator.Composite(baseline, waveform, (left, right) => left + right))
    .WithSeed(42)
    .WithGapProbability(0.25)
    .Build();
```

## Static assertions

`TimeSeriesAssert` is framework-agnostic and throws `TimeSeriesAssertionException` on failure.

```csharp
var expected = ChronoTimeSeriesGenerator
    .For<double>()
    .WithPeriod(Granularity.Hour)
    .StartingAt(start)
    .WithCount(3)
    .LinearTrend(initialValue: 5.0, step: 1.5)
    .Build();

var actual = ChronoTimeSeriesGenerator
    .For<double>()
    .WithPeriod(Granularity.Hour)
    .StartingAt(start)
    .WithCount(3)
    .LinearTrend(initialValue: 5.01, step: 1.5)
    .Build();

TimeSeriesAssert.Equal(expected, actual, tolerance: 0.05);
TimeSeriesAssert.ValueAtCloseTo(actual, start.AddHours(1), expectedValue: 6.5, tolerance: 0.05);
TimeSeriesAssert.HasPeriod(actual, Granularity.Hour);
TimeSeriesAssert.HasCount(actual, 3);
TimeSeriesAssert.HasNoGaps(actual);
```

## Fluent assertions

Import `Chrono.Testing` to use Chrono-specific FluentAssertions extensions.

```csharp
actual.Should()
    .HavePeriod(Granularity.Hour)
    .And.HaveCount(3)
    .And.ContainValueAt(start.AddHours(2), expectedValue: 8.0, tolerance: 0.05)
    .And.BeEquivalentTo(expected, tolerance: 0.05)
    .And.HaveAllValuesGreaterThan(4.0)
    .And.HaveNoGaps();
```

Other fluent checks include `HaveMinDate`, `HaveMaxDate`, `HaveSumCloseTo`, `BeStructurallyEquivalentTo`, and `OnlyContainValuesInRange`.
