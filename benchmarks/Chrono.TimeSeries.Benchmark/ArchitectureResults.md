# Period grids, slot storage and bounded stepwise aggregation

[Issue #108](https://github.com/rweritz/Chrono/issues/108) explores three changes.
Only [run aggregation](#bounded-stepwise-aggregation) ships in the library.
The two [grid and storage prototypes](Prototypes) are benchmark code shared with the
test project. There is still one public `SlotTimeSeries<T>`. The result rules in
[ADR-0002](../../docs/adr/0002-compatibility-and-specialized-timeseries-operations.md)
apply throughout. Arithmetic requires compatible grids, mixed families retain
sparse semantics and explicit resampling remains a separate operation.

| Proposal | Recommendation | Evidence |
| --- | --- | --- |
| Custom fixed durations | [Defer the public API](#grid-follow-up) | [Grid timings](#grid-adapter) |
| Chunked slot storage | [Keep contiguous storage as the default](#storage-follow-up) | [Workloads and peak memory](#slot-storage) |
| Stepwise aggregation | [Adopt run traversal](#bounded-stepwise-aggregation) | [Before and after](#aggregation-comparison) |

## Custom fixed durations

**Defer the public API.** The [fixed-grid experiment](Prototypes/FixedGrid.cs)
performs similarly to a built-in hour for insert and sum. Its lookup is faster
in this run. These figures cover a small adapter over the same contiguous
window. The custom sum returns the raw window, saving the result wrapper.
They do not measure changing every existing series to carry grid metadata.

A canonical Unix epoch origin makes independent definitions interoperable.
An optional explicit UTC instant also supports shifted operating days and
weekly anchors. Use the UTC ticks of the instant, never its local clock.
Equal durations are equivalent when their origins differ by an integral
number of intervals. Translate slot numbers between equivalent origins before
combining windows. A 60-minute grid starting on an hour matches `Period.Hour`.
Starting at 00:15 requires explicit resampling. A seven-day grid anchored on
Thursday at the epoch differs from the built-in Monday UTC week.

The prototype uses positive durations and checked slot conversion. Floor
division handles times before the origin. Fixed grouping requires both an
integer duration ratio that fits the window's factor and a target origin on
the source grid. Otherwise, floor each observation timestamp separately.
Seven-minute observations contribute once each to their enclosing hours,
which can have different counts. A ten-minute source shifted by 15 minutes
also needs this fallback despite the integral ratio.

### Grid follow-up

Before exposing constructor overloads, introduce a grid value on
`IReadOnlyTimeSeries<T>` with a default derived from the existing `Period`.
Keep enum constructors and names, numeric values and calendar arithmetic
unchanged. Reserve `NonStandard` for irregular timestamps. A distinct custom
discriminator needs its duration and origin together. Audit all enum switches,
including named descriptors and formula period binding, before accepting it.
Keep reading legacy enum values and use a versioned custom representation
with duration ticks and UTC origin ticks. Workbench currently stores period
names and validates them on import. Migrate those readers and writers together
and reject incomplete or unknown custom grids. Test round trips and mixed
operations before release.

## Chunked storage

The [prototype](Prototypes/ChunkedSlots.cs) uses a sorted directory keyed by
floor division of the absolute five-minute slot by chunk size. The first
write reserves a local window with its own presence bits. Removing the last
observation drops that entry. A stored zero remains present. Ordered iteration
visits only allocated windows. Intersection addition matches equal keys and
reuses contiguous operations inside each overlap, including SIMD on dense
spans. Directory lookup costs O(log chunks) and inserting a new key out of
order can shift the directory. Large gaps do not reserve intervening chunks.

**Reject an unconditional switch to chunks.** With 32 aligned clusters, 64-slot
chunks retained about 20 KiB per series and added two series in 3.35 µs.
Contiguous storage retained 862 KiB and took 71.59 µs. The same chunks more
than doubled dense addition time and retained more memory than contiguous
storage when observations were evenly spread. Sorted arrays handled both
sparse layouts well, particularly for ordered scans and addition. Contiguous
storage had the fastest random reads across all three layouts.

### Storage follow-up

Keep the contiguous path for dense spans. For sparse data use the existing
sorted family. Revisit an internal chunk strategy only for demonstrated
clustered workloads. A production trial would need to measure migration costs
and support arbitrary periods, unequal chunk sizes, all missing-value
policies and segment writes behind the same public slot type. The prototype
covers equal-size intersection only. Tests compare partial overlaps, negative
slots, large gaps, removals and stored zeroes against sorted points.

## Bounded stepwise aggregation

**Adopt** the [implementation for #55](../../src/Chrono.TimeSeries/TimeSeriesAggregation.cs)
([tracking issue](https://github.com/rweritz/Chrono/issues/55)). The API stays
the same. Use the arithmetic run cursor and append directly to a bounded
result with the first and last bucket boundaries. This eliminates the bucket
list and the second compaction pass. Other implementations of the bounded
interface retain single-slot reads through the shared cursor fallback.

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
are managed bytes per batch unless marked otherwise. Short iterations on a
shared host introduce noise. Several iterations ran below 100 ms. Treat
overlapping intervals as inconclusive.

### Grid adapter

[FixedGridBenchmarks](FixedGridBenchmarks.cs) builds a preallocated series
of 8,192 hourly doubles spanning the Unix epoch, probes 4,096 random hits or
sums into 342 UTC days including both partial days.

| Batch | Mean ± error (µs) | Allocated (B) |
| --- | ---: | ---: |
| InsertStandard | 40.98 ± 1.62 | 66712 |
| InsertCustom | 40.57 ± 0.82 | 66688 |
| LookupStandard | 14.20 ± 0.27 | 0 |
| LookupCustom | 10.21 ± 0.21 | 0 |
| SumStandard | 22.29 ± 2.93 | 2936 |
| SumCustom | 22.79 ± 2.42 | 2880 |

### Slot storage

[SlotStorageBenchmarks](SlotStorageBenchmarks.cs) builds from empty in time
order. Dense has 8,192 consecutive five-minute doubles. Clusters has 32 runs
of 64 points spaced 3,392 slots apart. Spread has 2,048 points every 51 slots.
The latter two occupy about 2% of their spans. Reads mix 2,048 random hits
with 2,048 random queries across a year (seed 108). Scan sums all explicit
observations in order. Add intersects two distinct series with identical
timestamps. The aligned clusters favor 64-slot chunks.

Each cell gives **µs ± error / allocated bytes** for one batch.

| Layout | Storage | Build | Random reads | Scan | Add |
| --- | --- | ---: | ---: | ---: | ---: |
| Dense | Contiguous | 46.10 ± 1.21 / 133,665 | 9.22 ± 0.28 / 0 | 73.12 ± 10.50 / 130 | 4.02 ± 0.62 / 66,712 |
| Dense | Sorted | 52.65 ± 4.08 / 262,409 | 94.25 ± 25.28 / 0 | 35.53 ± 11.84 / 66 | 9.13 ± 0.95 / 131,160 |
| Dense | Chunk64 | 142.84 ± 8.28 / 83,296 | 51.05 ± 3.00 / 0 | 59.56 ± 10.40 / 8,305 | 11.46 ± 0.79 / 83,296 |
| Dense | Chunk512 | 105.93 ± 7.64 / 68,817 | 36.24 ± 1.53 / 0 | 55.67 ± 3.45 / 1,137 | 9.52 ± 1.54 / 68,816 |
| Clusters | Contiguous | 234.45 ± 34.61 / 1,739,877 | 10.18 ± 0.97 / 0 | 19.10 ± 1.68 / 128 | 71.59 ± 14.74 / 855,920 |
| Clusters | Sorted | 12.93 ± 0.59 / 65,704 | 92.08 ± 34.20 / 0 | 7.25 ± 0.28 / 65 | 2.53 ± 0.35 / 32,856 |
| Clusters | Chunk64 | 28.91 ± 0.67 / 20,992 | 40.58 ± 1.22 / 0 | 15.25 ± 2.78 / 2,160 | 3.35 ± 0.35 / 20,992 |
| Clusters | Chunk512 | 43.03 ± 3.64 / 137,472 | 46.89 ± 10.34 / 0 | 16.09 ± 1.62 / 2,160 | 4.27 ± 1.19 / 20,992 |
| Spread | Contiguous | 234.94 ± 34.22 / 1,732,425 | 10.44 ± 0.68 / 0 | 19.82 ± 0.91 / 128 | 102.54 ± 18.47 / 849,518 |
| Spread | Sorted | 14.99 ± 2.51 / 65,704 | 151.93 ± 75.27 / 0 | 7.88 ± 1.28 / 64 | 2.59 ± 0.53 / 32,856 |
| Spread | Chunk64 | 139.50 ± 17.63 / 1,071,393 | 138.04 ± 10.40 / 0 | 53.08 ± 5.64 / 104,561 | 218.17 ± 20.05 / 418,658 |
| Spread | Chunk512 | 78.14 ± 6.44 / 876,817 | 78.53 ± 16.70 / 0 | 23.11 ± 1.57 / 13,168 | 98.17 ± 31.85 / 795,217 |

Each memory probe ran in a separate process. After setup, it retained 32
additional series, then measured the change in managed heap size across full
collections per added series. Peak resident memory covers the whole process,
including runtime, setup and transient growth. Both are approximate.

| Layout | Storage | Retained KiB/series | Peak RSS (MiB) |
| --- | --- | ---: | ---: |
| Dense | Contiguous | 65.1 | 26.6 |
| Dense | Sorted | 128.1 | 32.7 |
| Dense | Chunk64 | 78.8 | 23.5 |
| Dense | Chunk512 | 66.5 | 23.1 |
| Clusters | Contiguous | 861.7 | 48.8 |
| Clusters | Sorted | 32.1 | 23.6 |
| Clusters | Chunk64 | 19.8 | 21.4 |
| Clusters | Chunk512 | 133.2 | 25.2 |
| Spread | Contiguous | 845.1 | 61.4 |
| Spread | Sorted | 32.3 | 23.6 |
| Spread | Chunk64 | 1013.8 | 56.2 |
| Spread | Chunk512 | 850.4 | 49.5 |

### Aggregation comparison

[RunAggregationBenchmarks](RunAggregationBenchmarks.cs) uses 30 UTC days
of five-minute doubles (8,640 slots). Values change every slot or every
2,880 slots. Hour produces 720 buckets and Day produces 30. Both builds use
the same driver through the bounded interface. The baseline is `1a2f163`.

| Method | Run slots | Target | Baseline µs ± error | New µs ± error | Speedup | Baseline KiB | New KiB |
| --- | ---: | --- | ---: | ---: | ---: | ---: | ---: |
| Sum | 1 | Hour | 1442.20 ± 145.94 | 53.746 ± 1.832 | 26.8× | 64.81 | 32.62 |
| Count | 1 | Hour | 514.70 ± 51.23 | 5.313 ± 0.210 | 96.9× | 32.43 | 0.25 |
| Sum | 1 | Day | 462.80 ± 28.21 | 37.671 ± 1.708 | 12.3× | 2.46 | 1.39 |
| Count | 1 | Day | 449.50 ± 47.36 | 0.349 ± 0.009 | 1288.0× | 1.31 | 0.25 |
| Sum | 2880 | Hour | 201.00 ± 18.26 | 23.152 ± 2.112 | 8.7× | 32.56 | 0.38 |
| Count | 2880 | Hour | 200.90 ± 11.95 | 5.253 ± 0.103 | 38.2× | 32.43 | 0.25 |
| Sum | 2880 | Day | 189.50 ± 5.66 | 31.485 ± 1.496 | 6.0× | 1.44 | 0.38 |
| Count | 2880 | Day | 194.00 ± 4.76 | 0.386 ± 0.055 | 502.5× | 1.31 | 0.25 |

### Reproduction

Run from the repository root. For the baseline, copy only
`RunAggregationBenchmarks.cs` into the benchmark project at `1a2f163`
and repeat the first command. Run the two builds sequentially.

```bash
project=benchmarks/Chrono.TimeSeries.Benchmark
dotnet run -c Release --project "$project" -- --filter '*RunAggregation*' \
  --launchCount 1 --warmupCount 7 --iterationCount 12 --iterationTime 200
dotnet run -c Release --project "$project" -- --filter '*FixedGridBenchmarks*' '*SlotStorageBenchmarks*' \
  --launchCount 1 --warmupCount 4 --iterationCount 10 --iterationTime 100
for layout in Dense Clusters Spread; do
  for backend in Contiguous Sorted Chunk64 Chunk512; do
    dotnet "$project/bin/Release/net10.0/Chrono.TimeSeries.Benchmark.dll" --storage-memory "$layout" "$backend"
  done
done
```
