# Bounded stepwise aggregation over change-point runs

Historical measurements for the removed stepwise type. See [profile results](ProfileResults.md) for the current API.

[Issue #55](https://github.com/rweritz/Chrono/issues/55) covers aggregation
and explicit resampling. Both now reuse the arithmetic run cursor and append
directly to a bounded result with the first and last bucket boundaries.
This eliminates the bucket list and the second compaction pass. Other
implementations of the bounded interface retain single-slot reads through
the shared cursor fallback.

For each occupied target bucket, find the exclusive source limit by exact
slot grouping or by rounding the next UTC boundary up to a source slot.
Cap the final bucket at the inclusive logical end, avoiding construction of
a timestamp beyond year 9999. Finer grids carry the last completed value
between observations. A constant hourly value of 5 over a UTC day contributes
24 observations, sum 120 and average 5.

Count takes the difference between slot limits. Min and max consume one value
per run fragment. Explicit resampling needs only one representative value
but still validates the full count and rejects collisions. Sum, average and
custom aggregators call `Add` in original order for every logical observation.
Multiplication could change floating-point rounding, intermediate overflow
or user-defined behavior. Average keeps the checked count conversion.
Consequently these operations still cost linear time in logical observations,
but avoid per-slot date conversion and binary search. Tests use a per-slot
reference for partial buckets, fixed and calendar grids, changes at boundaries,
logical endpoints and canonical change-points.

## Measurements

Release, BenchmarkDotNet 0.13.12, .NET 10.0.4 (SDK 10.0.104), Linux x64
Debian 13, AMD EPYC 9V74, AVX-512, three visible logical cores with a two-CPU
quota. Times are batch means ± half the 99.9% confidence interval. Allocations
are managed KiB per batch. Timing varied across iterations on the shared
host. Even with this variation, the intervals for the baseline and the new
implementation are separate in all eight cases.

[RunAggregationBenchmarks](RunAggregationBenchmarks.cs) uses 30 UTC days
of five-minute doubles (8,640 slots). Values change every slot or every
2,880 slots. Hour produces 720 buckets and Day produces 30. Both builds use
the same driver through the bounded interface. The baseline is `1a2f163`.

| Method | Run slots | Target | Baseline µs ± error | New µs ± error | Speedup | Baseline KiB | New KiB |
| --- | ---: | --- | ---: | ---: | ---: | ---: | ---: |
| Sum | 1 | Hour | 2036.30 ± 381.57 | 91.905 ± 15.123 | 22.2× | 64.81 | 32.62 |
| Count | 1 | Hour | 782.20 ± 114.05 | 9.477 ± 2.763 | 82.5× | 32.43 | 0.25 |
| Sum | 1 | Day | 739.50 ± 116.69 | 68.831 ± 21.525 | 10.7× | 2.46 | 1.39 |
| Count | 1 | Day | 786.10 ± 160.92 | 0.602 ± 0.214 | 1305.6× | 1.32 | 0.25 |
| Sum | 2880 | Hour | 360.80 ± 83.53 | 31.579 ± 4.390 | 11.4× | 32.56 | 0.38 |
| Count | 2880 | Hour | 373.00 ± 143.99 | 8.982 ± 2.281 | 41.5× | 32.43 | 0.25 |
| Sum | 2880 | Day | 299.50 ± 78.15 | 42.452 ± 8.290 | 7.1× | 1.44 | 0.38 |
| Count | 2880 | Day | 348.40 ± 76.26 | 0.519 ± 0.149 | 671.7× | 1.31 | 0.25 |

### Reproduction

Run from the repository root. For the baseline, copy only
`RunAggregationBenchmarks.cs` into the benchmark project at `1a2f163`
and repeat the benchmark command. Run the two builds sequentially.

```bash
project=benchmarks/Chrono.TimeSeries.Benchmark
dotnet run -c Release --project "$project" -- --filter '*RunAggregation*' \
  --launchCount 1 --warmupCount 7 --iterationCount 12 --iterationTime 200
```
