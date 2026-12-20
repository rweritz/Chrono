# Choosing A Time-Series Type

Chrono has several storage types because time-series workloads differ in more than point count. Choose based on the shape of the timeline, the meaning of missing slots, and whether the series has a bounded logical range.

## Quick Choice

| Workload | Recommended type | Why |
|---|---|---|
| Dense, fixed-step data with a known regular period | `SlotTimeSeries<T>` | O(1) slot addressing and compact presence tracking make dense reads and arithmetic fast. |
| Fixed-step data with gaps or misses | `SlotTimeSeries<T>` for a compact window, `SortedArrayTimeSeries<T>` for wide gaps | A slot array reserves space for every position between the first and last observations. |
| Irregular or very wide sparse timestamps | `SortedArrayTimeSeries<T>` | Stores explicit points without allocating the empty range. Ordered data is compact and predictable. |
| Calendar periods such as month or year | `SlotTimeSeries<T>` | Calendar addressing uses whole months and supports strict or truncating alignment. |
| A bounded range with long runs of the same value | `StepwiseTimeSeries<T>` | Stores change points instead of every logical slot and exposes the logical range explicitly. |
| Operations mixing storage families | Use `Try*As...` when the output shape matters | Chrono routes mixed-family operations safely, while explicit specialization lets callers request a result representation. |

These are starting points, not guarantees. Run the benchmark scenario that matches your data shape with your own point counts, value type, and operation mix before making a production choice.

## Storage and performance

For example, one day of five-minute readings spans 288 slots. A slot series can address each reading directly. Two readings a year apart span more than 100,000 slots on the same grid. A sorted array stores just the two timestamps and values, with O(log n) lookup.

Use `Period.NonStandard` with sorted arrays for arbitrary timestamps. Use a stepwise series when a value persists until the next change. Missing slots in either sparse implementation stay absent.

See the [arithmetic measurements](../../benchmarks/Chrono.TimeSeries.Benchmark/ArithmeticResults.md) and [benchmark guide](benchmarks.md) for timings and workload definitions.

### Dense ordered lookup

Mean time in microseconds to read every observation in a five-minute series of `double` values. The uncertainty is the half-width of BenchmarkDotNet's 99.9% confidence interval. Neither implementation allocated managed memory during lookup.

| Storage | 1,000 points | 10,000 points | 100,000 points |
|---|---:|---:|---:|
| `SlotTimeSeries<double>` | 3.39 ± 0.08 | 35.97 ± 3.93 | 344.57 ± 12.87 |
| `SortedArrayTimeSeries<double>` | 21.43 ± 1.87 | 454.82 ± 40.17 | 4,668.12 ± 73.40 |

Measured on an AMD EPYC 9V74 running Debian 13, .NET SDK 10.0.104 and BenchmarkDotNet 0.13.12. This workload measures a dense scan by timestamp. For sparse data, also measure the memory needed to store the full window.

## Choosing a benchmark

| Question | Run | What to compare |
|---|---|---|
| Is a regular dense grid worth a slot array? | `*DenseFixedStepBenchmarks*` | `Slot` versus `SortedArray` for your dominant operation. |
| How do misses affect a fixed grid? | `*GappedFixedStepBenchmarks*` | Vary `Occupancy` and compare hit/miss/mixed lookup, aggregation, and resampling. |
| Does the empty range dominate memory or setup? | `*SparseIrregularBenchmarks*` | Compare wide and clustered shapes; include insert, remove, lookup, and aggregate operations. |
| Are month/year boundaries the bottleneck? | `*CalendarPeriodBenchmarks*` | Compare `Slot` and `SortedArray`. Use truncate-mode cases only when that is your alignment policy. |
| Is the data mostly runs rather than observations? | `*StepwiseBenchmarks*` | Compare logical lookup and change-point writes against the materialized sparse equivalents. |
| What happens when inputs use different families? | `*MixedFamily*` | Compare default routing with explicit `Try...AsSlotTimeSeries` and `Try...AsBoundedStepwiseTimeSeries` results. |

## Running The Suite

Run all discovered scenarios with the standard BenchmarkDotNet job. This is a large suite and can take a long time because each parameterized method is measured separately:

```bash
dotnet run --project benchmarks/Chrono.TimeSeries.Benchmark/Chrono.TimeSeries.Benchmark.csproj -c Release -- --filter "*Benchmarks*"
```

To reproduce the ordered lookup comparison, run the filtered benchmark.

```bash
dotnet run --project benchmarks/Chrono.TimeSeries.Benchmark/Chrono.TimeSeries.Benchmark.csproj -c Release -- --filter "*DenseFixedStepBenchmarks.OrderedLookup*" --inProcess --warmupCount 3 --iterationCount 6 --iterationTime 120
```

BenchmarkDotNet writes reports below `BenchmarkDotNet.Artifacts/`. Do not compare results across machines without recording the runtime, CPU features, operating system, job, point counts, and scenario parameters.
