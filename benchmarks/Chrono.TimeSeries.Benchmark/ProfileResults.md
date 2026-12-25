# Choosing a storage profile from measurements

The [raw results](ProfileResults.csv) contain 2,949 measured cases across 20 input shapes and 45 operation labels. All values are doubles. The three regular profiles share the same grid and observations. The Irregular column uses the exact same instants for 19 comparisons, then adds a separate case with actual off-grid events. Irregular series have no grid for segment assignment, run enumeration or direct mixed arithmetic with regular inputs.

## What changes the choice

- **Frequent reads and point edits favor Performance.** On 4,096 observations with a change every 97 slots, a shuffled pass took 14.2 µs versus about 49 µs on paged profiles. A batch of 64 random updates took 0.44 µs with no allocation, compared with 7.67 µs and 22,512 B on Balanced and 27.71 µs and 37,848 B on MemoryEfficient.
- **Long uniform ranges favor MemoryEfficient.** Four full pages occupied 420 bytes of array payload, 98.7% less than Performance. Filling that range in one call took about 0.20 µs. A page interrupted by a gap or change needs individual blocks. Even a very long constant series uses storage proportional to the number of pages.
- **Repeated values with edits often favor Balanced.** Both paged profiles used 3,972 bytes after compaction on Runs97, 88.1% less than Performance. A shuffled load followed by optimization took 91 µs and allocated 27,896 B on Balanced versus 982 µs and 1,408,568 B on MemoryEfficient. Before optimization the latter retained fewer bytes, 3,940 versus 24,772. Eager compaction exchanges temporary allocations and CPU time for lower retained memory during edits.
- **Wide gaps change the cost of arithmetic and aggregation.** On Clusters, 4,096 points in 64 clusters across 1,048,576 slots, hourly sums took 49 µs on Balanced versus 1,456 µs on Performance. For 64 scattered events across 65,536 slots, sorted arrays were smallest and fastest for sums. They take linear time to shift the tail on out-of-order insertion.
- **Compression has a cost on dense, changing data.** With 4,096 distinct values, paged buffers used 8.4% more memory than Performance. Dense addition took 2.04 µs on Performance, 24.19 µs on Balanced and 39.57 µs on MemoryEfficient. Prefer contiguous storage for this workload.

## Retained array payload by shape

Values are bytes after explicit optimization. The count includes page directory arrays and sorted key caches. Object and array headers are excluded. Many small arrays increase actual heap use, so the CSV includes array counts. For example, Runs97 uses 49 arrays on each paged profile and two on Performance. The public `GetStatistics().BufferBytes` omits directory and cache arrays.

| Shape | Span | Points | Performance | Balanced | MemoryEfficient | Irregular |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Small | 128 | 128 | 1,040 | 932 | 932 | 2,048 |
| Varying | 4,096 | 4,096 | 33,280 | 36,068 | 36,068 | 65,536 |
| Constant | 4,096 | 4,096 | 33,280 | 3,300 | 420 | 65,536 |
| Runs16 | 4,096 | 4,096 | 33,280 | 5,348 | 5,348 | 65,536 |
| Runs97 | 4,096 | 4,096 | 33,280 | 3,972 | 3,972 | 65,536 |
| Alternating | 4,096 | 4,096 | 33,280 | 4,324 | 4,324 | 65,536 |
| Cycle4 | 4,096 | 4,096 | 33,280 | 7,396 | 7,396 | 65,536 |
| Cycle8 | 4,096 | 4,096 | 33,280 | 9,444 | 9,444 | 65,536 |
| Gaps01 | 4,096 | 41 | 33,280 | 3,484 | 3,484 | 656 |
| Gaps10 | 4,096 | 410 | 33,280 | 6,580 | 6,580 | 6,560 |
| Gaps50 | 4,096 | 2,048 | 33,280 | 19,684 | 19,684 | 32,768 |
| Gaps90 | 4,096 | 3,686 | 33,280 | 32,788 | 32,788 | 58,976 |
| Gaps50Runs | 4,096 | 2,048 | 33,280 | 3,940 | 3,940 | 32,768 |
| Wide | 65,536 | 64 | 532,480 | 32,284 | 31,612 | 1,024 |
| Clusters | 1,048,576 | 4,096 | 8,519,680 | 113,316 | 84,420 | 65,536 |
| Monthly | 1,024 | 1,024 | 8,320 | 2,308 | 2,308 | 16,384 |
| LargeRuns | 65,536 | 65,536 | 532,480 | 62,292 | 62,292 | 1,048,576 |
| LargeGaps | 65,536 | 6,554 | 532,480 | 59,284 | 59,284 | 104,864 |
| LargeVarying | 65,536 | 65,536 | 532,480 | 575,940 | 575,940 | 1,048,576 |
| OffGrid | 4,096 | 2,048 | — | — | — | 32,768 |

Runs16 and Runs97 change every 16 or 97 positions. Alternating, Cycle4 and Cycle8 repeat palettes of two, four or eight values. The Gaps suffix gives percent **occupied**. LargeGaps is 10% occupied. Gaps50Runs and LargeGaps change values every 97 grid slots before subsampling. Small changes every 17 slots and Monthly every six months.

## Selected operations

Median microseconds per complete call over nine trials. The table includes optimized inputs for reads and fresh inputs for construction. An em dash marks a case without a corresponding operation. See the [CSV](ProfileResults.csv) for quartiles, batch sizes, items, allocations and all other cases.

| Shape | Operation | Performance | Balanced | MemoryEfficient | Irregular |
| --- | --- | ---: | ---: | ---: | ---: |
| Varying | OrderedInsert | 34.379 | 79.872 | 97.377 | 20.150 |
| Varying | RandomInsert | 68.379 | 91.088 | 2,360.068 | 1,248.311 |
| Varying | BinaryAdd | 2.042 | 24.190 | 39.571 | 4.906 |
| Varying | Sum | 10.802 | 33.420 | 37.008 | 78.542 |
| Runs97 | OrderedInsertAndOptimize | 34.827 | 89.322 | 92.213 | 21.492 |
| Runs97 | RandomInsertAndOptimize | 58.250 | 91.330 | 982.132 | 1,175.062 |
| Runs97 | RandomLookup | 14.167 | 49.505 | 48.843 | 263.260 |
| Runs97 | RandomUpdate | 0.441 | 7.672 | 27.711 | 1.672 |
| Runs97 | Remove | 0.471 | 7.051 | 20.550 | 25.928 |
| Runs97 | RemoveSegment | 0.291 | 0.310 | 0.270 | 0.722 |
| Runs97 | GetRuns | 29.496 | 3.751 | 3.746 | — |
| Runs97 | Enumerate | 69.779 | 79.359 | 79.803 | 36.445 |
| Runs97 | ScalarMultiply | 1.439 | 1.582 | 1.981 | 2.820 |
| Runs97 | BinaryAdd | 1.700 | 7.647 | 8.182 | 4.601 |
| Runs97 | Average | 10.924 | 30.671 | 30.775 | 79.355 |
| Runs97 | Resample | 182.189 | 117.141 | 124.623 | 140.649 |
| Constant | SegmentFill | 1.199 | 1.433 | 0.197 | — |
| Constant | ScalarMultiply | 1.310 | 1.255 | 0.322 | 2.811 |
| Gaps50Runs | MissLookup | 5.528 | 19.148 | 19.670 | 56.865 |
| Gaps50Runs | ScalarMultiply | 5.798 | 1.559 | 2.084 | 1.700 |
| Gaps50Runs | UnionWithZero | 7.422 | 51.162 | 48.476 | 7.756 |
| Gaps50Runs | Intersection | 3.180 | 17.101 | 18.128 | 5.217 |
| Wide | Sum | 79.458 | 6.705 | 7.747 | 3.789 |
| Wide | BinaryAdd | 48.687 | 11.448 | 14.470 | 0.122 |
| Clusters | RandomInsert | 27,313.735 | 101.185 | 1,665.088 | 1,199.893 |
| Clusters | Sum | 1,456.174 | 49.158 | 52.214 | 91.012 |
| Clusters | Count | 1,450.480 | 30.640 | 33.793 | 83.218 |
| Monthly | TruncateLookup | 11.388 | 22.813 | 23.186 | — |
| Monthly | Sum | 2.590 | 5.658 | 5.883 | 30.454 |
| LargeRuns | GetRuns | 416.344 | 58.559 | 59.579 | — |
| LargeRuns | ScalarMultiply | 42.810 | 29.701 | 36.274 | 86.520 |
| OffGrid | OrderedInsert | — | — | — | 10.178 |
| OffGrid | RandomInsert | — | — | — | 297.444 |
| OffGrid | Sum | — | — | — | 48.944 |

## Mixed profiles

These medians are for intersection addition on Runs97, in microseconds per 4,096-point result. Rows are the left input. A contiguous and a compressed operand require alignment into a common block layout. Keeping frequently combined inputs in the same profile can save substantial time.

| Left / right | Performance | Balanced | MemoryEfficient |
| --- | ---: | ---: | ---: |
| Performance | 1.70 | 52.40 | 53.46 |
| Balanced | 51.78 | 7.65 | 8.52 |
| MemoryEfficient | 51.87 | 8.52 | 8.18 |

## BenchmarkDotNet cross-check

Twelve focused runs on Runs97 used BenchmarkDotNet 0.13.12 in process, three warmups and six measured iterations targeting 120 ms each. Values below are means in microseconds with the half-width of the reported 99.9% confidence interval. A segment fill constructs a fresh constant series. The other three operations use the 97-slot runs.

| Operation | Performance | Balanced | MemoryEfficient |
| --- | ---: | ---: | ---: |
| RandomLookup | 14.216 ± 0.091 | 48.035 ± 1.668 | 49.069 ± 1.552 |
| GetRuns | 24.279 ± 0.841 | 3.757 ± 0.086 | 3.729 ± 0.053 |
| ScalarMultiply | 1.305 ± 0.046 | 1.571 ± 0.024 | 2.214 ± 0.105 |
| SegmentFill | 1.246 ± 0.112 | 1.474 ± 0.065 | 0.207 ± 0.013 |

## Reproduction and limits

Both runs used Release, .NET 10.0.4, SDK 10.0.104, Debian 13, an AMD EPYC 9V74 cloud host and disabled tiered compilation. BenchmarkDotNet ran at normal process priority because the host denied high priority. These are measurements from one machine. Allocation-heavy operations, particularly large contiguous arrays, varied across runs. Recheck the relevant shape locally before relying on small differences or extrapolating across sizes.

See the [matrix methodology and commands](../../docs/users/benchmarks.md) and [input generator](ProfileWorkload.cs). To reproduce the cross-check after a Release build, run from the repository root.

```bash
DOTNET_TieredCompilation=0 dotnet run --no-build --project benchmarks/Chrono.TimeSeries.Benchmark -c Release -- \
  --filter '*Benchmark.ProfileBenchmarks.RandomLookup*Runs97*' '*Benchmark.ProfileBenchmarks.SegmentFill*Runs97*' \
           '*Benchmark.ProfileBenchmarks.GetRuns*Runs97*' '*Benchmark.ProfileBenchmarks.ScalarMultiply*Runs97*' \
  --inProcess --warmupCount 3 --iterationCount 6 --iterationTime 120
```
