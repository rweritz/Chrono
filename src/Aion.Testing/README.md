# Aion.Testing

Aion.Testing helps you generate repeatable series and check observations using `TimeSeriesAssert` or FluentAssertions-style `series.Should()` calls.

## Install

```bash
dotnet add package Aion.Testing
```

Aion.Testing references Aion and FluentAssertions, so test projects only need to reference this package for the helper APIs shown below.

## Deterministic generators

Use `TimeSeriesGenerator` to generate constants, random walks, trends, step functions, seasonal waves, sawtooth waves, and impulses.

```csharp
using Aion;
using Aion.Testing;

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

Builders return `TimeSeries<T>`. Regular grids default to `TimeSeriesProfile.Performance`. Use `.WithProfile(...)` to select `Balanced` or `MemoryEfficient`. A `Granularity.NonStandard` fixture uses irregular storage and keeps the supplied start timestamp.

For one-off fixtures, `AionTimeSeriesGenerator.For<T>()` lets you configure the granularity, start, count, seed, profile and value pattern in one chain.

## Sparse gaps

Sparse generation removes observations, so their timestamps have no value. The same seed and probability produce the same missing timestamps.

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

## Composite and waveform generators

Reusable `TimeSeriesGenerator` builders can be composed. This example combines a linear trend with a sawtooth waveform, then removes deterministic gaps.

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

`TimeSeriesAssert` is framework-agnostic. It throws `TimeSeriesAssertionException` when a check fails, so it works from xUnit, NUnit, MSTest, or custom test harnesses.

```csharp
var expected = AionTimeSeriesGenerator
    .For<double>()
    .WithGranularity(Granularity.Hour)
    .StartingAt(start)
    .WithCount(3)
    .LinearTrend(initialValue: 5.0, step: 1.5)
    .Build();

var actual = AionTimeSeriesGenerator
    .For<double>()
    .WithGranularity(Granularity.Hour)
    .StartingAt(start)
    .WithCount(3)
    .LinearTrend(initialValue: 5.01, step: 1.5)
    .Build();

TimeSeriesAssert.Equal(expected, actual, tolerance: 0.05);
TimeSeriesAssert.ValueAtCloseTo(actual, start.AddHours(1), expectedValue: 6.5, tolerance: 0.05);
TimeSeriesAssert.HasGranularity(actual, Granularity.Hour);
TimeSeriesAssert.HasCount(actual, 3);
TimeSeriesAssert.HasNoGaps(actual);
```

Other static checks include `AllValuesInRange`, `HasDateRange`, and `SumCloseTo`.

## FluentAssertions style

Import `Aion.Testing` to make Aion's time-series-specific `Should()` extensions available.

```csharp
actual.Should()
    .HaveGranularity(Granularity.Hour)
    .And.HaveCount(3)
    .And.ContainValueAt(start.AddHours(2), expectedValue: 8.0, tolerance: 0.05)
    .And.BeEquivalentTo(expected, tolerance: 0.05)
    .And.HaveAllValuesGreaterThan(4.0)
    .And.HaveNoGaps();
```

Fluent checks also include `HaveMinDate`, `HaveMaxDate`, `HaveSumCloseTo`, `BeStructurallyEquivalentTo`, and `OnlyContainValuesInRange`.
