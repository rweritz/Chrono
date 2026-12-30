# Benchmarks

Read the [profile results](https://github.com/rweritz/Chrono/blob/main/benchmarks/Chrono.TimeSeries.Benchmark/ProfileResults.md) or inspect the [raw matrix](https://github.com/rweritz/Chrono/blob/main/benchmarks/Chrono.TimeSeries.Benchmark/ProfileResults.csv). For recommendations by workload, see [Choosing a profile](choosing-a-time-series.md).

## Repeat the matrix

Use the .NET 10 SDK and a quiet machine. From the repository root, run the following in a POSIX shell.

```bash
project=benchmarks/Chrono.TimeSeries.Benchmark
dotnet build "$project" -c Release
DOTNET_TieredCompilation=0 dotnet run --no-build --project "$project" -c Release -- \
  --adaptive-matrix --output ProfileResults.csv
```

Append `--shape Runs97` to select one data shape. The matrix uses seeded inputs and rotates the profile order for each of nine trials. It warms each case three times and calibrates batches to approximately 2 ms, capped at 2,048 calls. Mutations use one call per trial and fresh fixtures prepared outside the timer. Read operations use optimized input. Each input is checked for expected count, values and gaps before timing.

Each row describes one operation on one input. `MedianUs`, `P25Us` and `P75Us` are microseconds for the **whole operation**, including creation of any returned series. `Items` gives the number of inputs or requested slots for that operation. For example, `RandomUpdate` edits at most 64 existing points and `SegmentFill` creates a fresh series covering the full span. `AllocatedBytes` is the median managed allocation on the executing thread per call.

`BufferBytes` sums reachable array payloads at capacity on the optimized **input**, including dictionary entries, buckets, page keys, block metadata, masks, selectors and numeric data. `Arrays` counts those arrays. These figures exclude object headers, array headers and runtime overhead. `BeforeOptimizeBytes` uses the ordered input before explicit compaction. `RandomBufferBytes` uses the shuffled input before compaction. The latter is blank where the matrix skips shuffled construction above 4,096 observations to limit quadratic array shifts. Capacity hints cover the grid span or exact irregular point count.

## Investigate a workload with BenchmarkDotNet

```bash
dotnet run --project benchmarks/Chrono.TimeSeries.Benchmark -c Release -- --list flat
dotnet run --project benchmarks/Chrono.TimeSeries.Benchmark -c Release -- --filter '*DenseFixedStepBenchmarks*'
```

Without arguments the project runs every BenchmarkDotNet scenario. Filters can also include the method and parameters.

| Scenario | What it exercises |
| --- | --- |
| `ProfileBenchmarks` | Representative cross-checks of the matrix with memory diagnostics |
| `DenseFixedStepBenchmarks` | Fully populated quarter-hour series, 1,000 to 100,000 points |
| `GappedFixedStepBenchmarks` | Hit, miss and mixed reads, arithmetic, runs and rollups at 1%, 10%, 50% and 90% occupancy |
| `SparseIrregularBenchmarks` | Sorted UTC instants on sparse, clustered and genuinely off-grid inputs |
| `SeriesZoneBenchmarks` | Native and NodaTime insertion, lookup, addition, absolute points, values and Berlin projection over both 2026 transitions |
| `CalendarPeriodBenchmarks` | Monthly operations, truncation, yearly rollups and daily resampling |
| `RunBenchmarks` | Point edits, segment edits, deletion, growth, clear and compaction |
| `MixedProfileBenchmarks` | All nine ordered profile pairs under intersection and union |
| `ArithmeticBenchmarks` | Series and scalar arithmetic, including matched inputs with the throw policy |
| `RunAggregationBenchmarks` | Hourly and daily rollups over runs of 1, 32 or 960 slots |

The older arithmetic, sorted-array and run-aggregation reports in the benchmark folder describe previous APIs. Their inputs and environments differ from the current matrix.
