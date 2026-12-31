# Benchmarks

Read the [profile results](https://github.com/rweritz/aion/blob/main/benchmarks/Aion.Benchmark/ProfileResults.md) or inspect the [raw matrix](https://github.com/rweritz/aion/blob/main/benchmarks/Aion.Benchmark/ProfileResults.csv). For recommendations by workload, see [Choosing a profile](choosing-a-time-series.md).

## Repeat the matrix

Use the .NET 10 SDK and a quiet machine. From the repository root, run the following in a POSIX shell.

```bash
project=benchmarks/Aion.Benchmark
dotnet build "$project" -c Release
DOTNET_TieredCompilation=0 dotnet run --no-build --project "$project" -c Release -- \
  --adaptive-matrix --output ProfileResults.csv
```

Append `--shape Runs97` to select one data shape. The matrix uses seeded inputs and rotates the profile order for each of nine trials. It warms each case three times and calibrates batches to approximately 2 ms, capped at 2,048 calls. Mutations use one call per trial and fresh fixtures prepared outside the timer. Read operations use optimized input. Each input is checked for expected count, values and gaps before timing.

Each row describes one operation on one input. `MedianUs`, `P25Us` and `P75Us` are microseconds for the **whole operation**, including creation of any returned series. `Items` gives the number of inputs or requested slots for that operation. For example, `RandomUpdate` edits at most 64 existing points and `SegmentFill` creates a fresh series covering the full span. `AllocatedBytes` is the median managed allocation on the executing thread per call.

`BufferBytes` sums reachable array payloads at capacity on the optimized **input**, including dictionary entries, buckets, page keys, block metadata, masks, selectors and numeric data. `Arrays` counts those arrays. These figures exclude object headers, array headers and runtime overhead. `BeforeOptimizeBytes` uses the ordered input before explicit compaction. `RandomBufferBytes` uses the shuffled input before compaction. The latter is blank where the matrix skips shuffled construction above 4,096 observations to limit quadratic array shifts. Capacity hints cover the grid span or exact irregular point count.

## Investigate a workload with BenchmarkDotNet

```bash
dotnet run --project benchmarks/Aion.Benchmark -c Release -- --list flat
dotnet run --project benchmarks/Aion.Benchmark -c Release -- --filter '*DenseFixedStepBenchmarks*'
```

Without arguments the project runs every BenchmarkDotNet scenario. Filters can also include the method and parameters.

| Scenario | What it exercises |
| --- | --- |
| `ProfileBenchmarks` | Representative cross-checks of the matrix with memory diagnostics |
| `DenseFixedStepBenchmarks` | Fully populated quarter-hour series, 1,000 to 100,000 points |
| `GappedFixedStepBenchmarks` | Hit, miss and mixed reads, arithmetic, runs and rollups at 1%, 10%, 50% and 90% occupancy |
| `SparseIrregularBenchmarks` | Sorted UTC instants on sparse, clustered and genuinely off-grid inputs |
| `SeriesZoneBenchmarks` | Native and NodaTime insertion, lookup, addition, absolute points, values and Berlin projection over both 2026 transitions |
| `CalendarPeriodBenchmarks` | Monthly operations, explicit UTC flooring, yearly rollups and daily resampling |
| `RunBenchmarks` | Point edits, segment edits, deletion, growth, clear and compaction |
| `MixedProfileBenchmarks` | All nine ordered profile pairs under intersection and union |
| `ArithmeticBenchmarks` | Series and scalar arithmetic, including matched inputs with the throw policy |
| `RunAggregationBenchmarks` | Hourly and daily rollups over runs of 1, 32 or 960 slots |

The older arithmetic, sorted-array and run-aggregation reports in the benchmark folder describe previous APIs. Their inputs and environments differ from the current matrix.

## Compare PostgreSQL storage layouts (preview)

Use the .NET 10 SDK and a PostgreSQL 14+ server with LZ4 support. On a disposable benchmark server, set `AION_BENCH_POSTGRES` in the process environment to an Npgsql connection string for an existing administrative database (such as `postgres`). The account needs `CREATEDB`. Supply credentials outside the command line; BenchmarkDotNet inherits the variable.

```bash
dotnet run --project benchmarks/Aion.PostgreSQL.Benchmark -c Release -- --verify
dotnet run --project benchmarks/Aion.PostgreSQL.Benchmark -c Release -- --filter '*'
```

`--verify` checks persistence behavior without timing. Add `--job Dry` to the benchmark command to smoke-test all ten cases; use the default job for comparisons. The standalone project leaves the in-memory benchmark suite independent of PostgreSQL.

Both layouts use the same UTC five-minute series: 16,512 slots with every fourth slot absent, yielding 12,384 observations. Each reported time is for the entire operation:

| Workload | What one invocation measures |
| --- | --- |
| Bulk save | Save the whole series under an ID not currently stored |
| Range read | Read a half-open one-day window crossing a chunk boundary (216 observations) |
| Full read | Load all 12,384 observations |
| Single-point update | Replace one existing observation |
| Repeated appends | Append 64 consecutive observations, using a separate awaited one-point upsert per observation |

Each case creates its own uniquely named `aion_bench_…` database, uses the public persistence methods, and drops the database on cleanup. Fixture creation, seeding and resets are outside timing; write iterations start with the same logical data. If a run is forcibly terminated, it may leave its database behind. These are warm-server workload timings, not cold reads or disk/WAL measurements. Compare layouts for the same workload on the same quiet server.
