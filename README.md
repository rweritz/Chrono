# Aion

A high-performance time series library for .NET, built on .NET 10 and `System.Numerics.INumber<T>` for full generic math support. Aion provides efficient storage, arithmetic, and aggregation of time-aligned numeric data.

**A minimal, domain-agnostic Core API is a primary design goal.** Aion handles observations, time grids and numeric operations. Applications decide what a series represents. You can calculate with a series directly or use `WithMetadata` to attach your own identifiers, units and labels.

[Run Aion Workbench locally](https://github.com/rweritz/aion-workbench-example) to import CSV data, calculate formulas and compare versions on saved sheets. See the [release checks and scale measurements](https://github.com/rweritz/aion-workbench-example/blob/main/docs/validation/README.md) for reproducible validation.

## Features

- **Generic numeric types** — works with `int`, `double`, `decimal`, and any `INumber<T>` type
- **Explicit observations** — create `TimeSeries<T>` for a regular grid or exact irregular timestamps
- **Three regular profiles** — use contiguous slots for speed or adaptive blocks for gaps and repeated values
- **Segments and runs** — fill ranges, remove observations and enumerate adjacent equal values
- **Period alignment** — UTC by default, with optional [local calendar boundaries](docs/users/aggregation.md#local-calendars-and-reusable-plans) from half-days onward
- **Arithmetic operations** — element-wise Add, Subtract, Multiply, Divide between series, plus scalar operations
- **SIMD-accelerated math** — vectorized fast paths for `double` and `int` operations
- **Flexible aggregation** — Sum, Average, Min, Max, Count across time buckets (fixed and calendar-based)
- **Missing value policies** — Intersection, UnionWithZero, or Throw when combining series with mismatched timestamps

## Moving from Chrono

Aion starts at 0.1.0 with new package IDs. The [Chrono release history](CHANGELOG-Chrono.md) remains available. See the [migration guide](docs/users/time-series-types.md#migrating-from-the-previous-api) and the [package and namespace list](#packages).

## Quick Start

[Aion documentation](https://rweritz.github.io/aion/) · [Unreleased preview](https://rweritz.github.io/aion/preview/)

To install the first Aion release in a .NET 10 project, run the first command and add either optional package as needed.

```bash
dotnet add package Aion --version 0.1.0
dotnet add package Aion.NodaTime --version 0.1.0
dotnet add package Aion.Formulas --version 0.1.0
```

Run the [console walkthrough](examples/Quickstart/Program.cs) from the repository root with the .NET 10 SDK. It shows how a missing solar reading affects hourly subtraction and the daily total, then retrieves a series by device ID.

```bash
dotnet run --project examples/Quickstart
```

These examples target main. From a clone, create a console project and replace its Program.cs with the first example.

```bash
dotnet new console -o Quickstart
dotnet add Quickstart reference src/Aion/Aion.csproj
```

```csharp
using Aion;

// Create a 5-minute interval time series
var series = TimeSeries<double>.Create(Granularity.FiveMinutes, TimeSeriesProfile.Balanced);

var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
for (int i = 0; i < 12; i++)
    series[start.AddMinutes(5 * i)] = i * 1.5;

// Aggregate to hourly sums
var hourly = TimeSeriesAggregation.Sum(series, Granularity.Hour);

// Scalar multiplication
var scaled = TimeSeriesMath.Multiply(series, 2.0);
```

## Local calendar totals

Pass a named zone for calendar roll-ups. Every series defaults to UTC. In the preview, choose `GetUtcPoints()` to store or compare instants and `GetZonedPoints()` to display local times. Both readers return the same observations in instant order. See [how to migrate point reads from 0.1.0](docs/users/time-series-types.md#reading-zoned-timestamps).

```csharp
var berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
var plan = series.CreateAggregationPlan(Granularity.Day, berlin);
var daily = series.Sum(plan);
var counts = series.Count(plan);
var utc = daily.GetUtcPoints().Single();     // 2023-12-31 23:00 +00:00
var local = daily.GetZonedPoints().Single(); // 2024-01-01 00:00 +01:00
var monthly = daily.Sum(Granularity.Month); // Retains Berlin boundaries
```

[Calendar aggregation](docs/users/aggregation.md#local-calendars-and-reusable-plans) handles repeated hours, missing midnights and skipped dates. [Inspect coverage](docs/users/time-series-types.md#inspecting-coverage) to find missing intervals and changes in value.

## Storage and arithmetic

Choose a profile at creation time. `Performance` is the default for compact, frequently edited grids. `Balanced` compresses completed blocks and skips empty pages. `MemoryEfficient` also compacts random edits and uniform pages. Use `CreateIrregular()` for arbitrary timestamps.

```csharp
var hour = DateTimeOffset.UnixEpoch;
var load = TimeSeries<double>.Create(Granularity.Hour, TimeSeriesProfile.MemoryEfficient);
load.SetSegment(hour, hour.AddDays(1), 12);
load.Remove(hour.AddHours(1)); // A gap splits the run. Count is now 23.

var solar = TimeSeries<double>.Create(Granularity.Hour);
solar[hour] = 3;
var result = (load - solar) * 2d; // One point with value 18

var events = TimeSeries<double>.CreateIrregular();
events[hour.AddSeconds(17)] = 4;
```

Operators `+`, `-`, `*` and `/` accept another series with the same granularity and numeric type or a scalar on the right. They return a new series. Pairs use the intersection of timestamps. Use `TimeSeriesMath.Subtract(load, solar, MissingValuePolicy.UnionWithZero)` to include timestamps present on only one side.

See the [migration guide](docs/users/time-series-types.md#migrating-from-the-previous-api) for the breaking rename from `Period` to `Granularity` and earlier API changes.

## Application metadata

With just Aion, attach your own properties and index the views using application keys.

```csharp
using Aion;

var at = DateTimeOffset.UnixEpoch;
var a = TimeSeries<double>.Create(Granularity.Hour);
var b = TimeSeries<double>.Create(Granularity.Hour);
a[at] = 8;
b[at] = 3;

var load = a.WithMetadata(new Sensor("Plant A/42", ["indoor", "main"]));
var solar = b.WithMetadata(new Sensor("Roof-7", ["outdoor"]));
var byDevice = new Dictionary<string, TimeSeries<double, Sensor>>
{
    [load.Metadata.DeviceId] = load,
    [solar.Metadata.DeviceId] = solar
};
var indoor = byDevice.Values.Where(s => s.Metadata.Tags.Contains("indoor"));
var net = (load - solar).WithMetadata(new { Label = "Net" });
Console.WriteLine(net[at]); // 5

public record Sensor(string DeviceId, string[] Tags);
```

A view retains the source and observes later writes. Arithmetic returns plain data so you choose the result metadata. See [metadata lifetime](docs/users/time-series-types.md#application-metadata).

With Aion.Formulas, add the following statements before the record declaration. The aliases are independent of device IDs.

```csharp
var engine = new Aion.Formulas.FormulaEngine();
engine.Register("load", load);
engine.Register("solar", solar);
Console.WriteLine(engine.Evaluate("load - solar")[at]); // 5
```

Generated IDs last for one registration. Supply persistent IDs when reusing plans across restarts. For checked units in the preview, [migrate catalog entries to formula bindings](docs/users/named.md#migrate-from-named-series).

## Packages

| NuGet package | C# namespace | Use it for |
| --- | --- | --- |
| [Aion](docs/users/named.md) | `Aion` | Store, combine and aggregate observations. Attach application metadata and index series by your own keys. |
| [Aion.NodaTime](src/Aion.NodaTime/README.md) | `Aion.NodaTime` | Create and aggregate series with `Instant` and `DateTimeZone`. Share live views or copy snapshots. |
| [Aion.Formulas](src/Aion.Formulas/README.md) | `Aion.Formulas` | Compile and evaluate double-valued formulas, stream rollups and plan dependent calculations. |
| [Aion.EntityFrameworkCore.PostgreSQL (preview)](src/Aion.EntityFrameworkCore.PostgreSQL/README.md) | `Aion.EntityFrameworkCore.PostgreSQL` | Store series in PostgreSQL through your EF Core context, as compressed chunks or one row per point. See the package guide for NuGet installation. |

[Generators (preview)](docs/users/generation.md) in `Aion` and `Aion.NodaTime` produce deterministic observations without test dependencies.

Formulas depends on Core and Parlot. [Workbench](https://github.com/rweritz/aion-workbench-example) shows how to use both extensions with PostgreSQL, a background worker and an Angular client.

## Documentation

With the repository SDK, run `dotnet tool restore` then `dotnet docfx docs/docfx.json --serve`. Update guides and XML comments alongside API changes. See [building and publishing documentation](docs/publishing.md) for the versioned build and checks.

For detailed guides and API explanations, see the [**full documentation**](docs/users/index.md):

- [Getting Started](docs/users/getting-started.md) — installation & first time series
- [Time Series Types](docs/users/time-series-types.md) — factories, profiles and migration
- [Periods & Alignment](docs/users/periods-and-alignment.md) — granularity enum, validation, and slot math
- [Arithmetic Operations](docs/users/arithmetic-operations.md) — binary & scalar math, missing value policies
- [Aggregation](docs/users/aggregation.md) — Sum, Average, Min, Max, Count across time buckets
- [Benchmarks](docs/users/benchmarks.md) — performance characteristics and results

## Benchmarks

[Native and NodaTime comparison](docs/engineering/timestamp-benchmarks.md) includes plan creation, execution and interoperability.

See the [profile comparison](benchmarks/Aion.Benchmark/ProfileResults.md) for timings and memory across dense, gapped, repeated, calendar and irregular data. The [benchmark guide](docs/users/benchmarks.md) explains how to rerun the matrix and filter BenchmarkDotNet scenarios.

Run the full suite with BenchmarkDotNet.

```bash
dotnet run --project benchmarks/Aion.Benchmark/Aion.Benchmark.csproj -c Release
```

List or filter scenarios:

```bash
dotnet run --project benchmarks/Aion.Benchmark/Aion.Benchmark.csproj -c Release -- --list flat
dotnet run --project benchmarks/Aion.Benchmark/Aion.Benchmark.csproj -c Release -- --filter "*DenseFixedStepBenchmarks*"
```

See the [full benchmark guide](docs/users/benchmarks.md) for measurement details and filter examples.

## Requirements

- .NET 10.0 or later
- C# 12+ (for generic math / `INumber<T>`)

## Building & Testing

```bash
# Build
dotnet build Aion.slnx

# Run core and extension tests
dotnet test tests/Aion.Test
dotnet test tests/Aion.Formulas.Test

# Run benchmarks
dotnet run --project benchmarks/Aion.Benchmark/Aion.Benchmark.csproj -c Release
```

## Contributing

Contributions are welcome! Please read the [Contributing Guide](CONTRIBUTING.md) before submitting a pull request.

This project uses [Conventional Commits](https://www.conventionalcommits.org/) and automated releases via [release-please](https://github.com/googleapis/release-please). PR titles must follow the conventional commit format (e.g., `feat: add new feature`, `fix: resolve bug`).

## License

This project is licensed under the [MIT License](LICENSE).
