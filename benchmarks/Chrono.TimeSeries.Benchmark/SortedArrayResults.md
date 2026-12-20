# Sorted array insertion and arithmetic

BenchmarkDotNet 0.13.12 measured the existing `SparseIrregularBenchmarks` on
revision `be7a896` and with the sorted array changes. The Wide case uses 10,000
double values at irregular five-minute intervals. The two inputs share 5,000
timestamps, so intersection returns 5,000 points and union returns 15,000.

| Method | Before (µs) | After (µs) | Before (KiB) | After (KiB) |
| --- | ---: | ---: | ---: | ---: |
| OrderedInsert | 265.95 ± 9.68 | 101.92 ± 5.37 | 156.34 | 156.34 |
| RandomInsert | 5870.92 ± 140.66 | 5756.02 ± 129.66 | 156.50 | 156.45 |
| ScalarMultiply | 14.46 ± 0.95 | 7.20 ± 0.17 | 312.63 | 156.34 |
| BinaryAddIntersection | 26.56 ± 0.89 | 24.63 ± 0.32 | 234.51 | 156.34 |
| BinaryAddUnionWithZero | 115.23 ± 7.82 | 79.38 ± 8.46 | 548.60 | 313.30 |

Times are means per full operation with BenchmarkDotNet's 99.9% confidence
interval half-widths. Memory is managed allocation per operation. Random
insertion showed no clear change. Runs used .NET 10.0.4, SDK 10.0.104, x64
AMD EPYC 9V74, workstation GC and normal process priority. One optimized run
overlapped a test build and was discarded. Both reported runs ran without
concurrent builds.

Ordered writes skip binary search when the timestamp follows the last key.
Math results take ownership of fresh arrays. This reduces copying, though
results can retain up to twice their logical size in capacity. Results below
half occupancy shrink to fit. Scalar operations still copy the source keys
so the two series can be edited independently.

## Reproduce

Run from the repository root on each revision using the same machine.

```bash
dotnet run --project benchmarks/Chrono.TimeSeries.Benchmark -c Release -- \
  --filter '*SparseIrregularBenchmarks.OrderedInsert*10000*SortedArray*Wide*' \
           '*SparseIrregularBenchmarks.RandomInsert*10000*SortedArray*Wide*' \
           '*SparseIrregularBenchmarks.ScalarMultiply*10000*SortedArray*Wide*' \
           '*SparseIrregularBenchmarks.BinaryAdd*10000*SortedArray*Wide*' \
  --inProcess --warmupCount 5 --iterationCount 10 --iterationTime 200
```

## Fixed-period aggregation

Compared with 8739b46, flooring UTC ticks directly reduced hourly sum time
for 10,000 sorted points from 101.9 ± 2.0 to 41.27 ± 5.33 µs (clustered)
and 112.7 ± 3.59 to 43.86 ± 4.55 µs (wide). Allocations stayed at 172.01
and 156.34 KiB respectively. Use the same command with the filter
`'*SparseIrregularBenchmarks.AggregateSum*10000*SortedArray*'`.

## Slot validation and addressing

Compared with 84dc280, computing the signed slot and alignment remainder
together gave the following times in µs for 100,000 dense points.

| Method | Fixed before | Fixed after | Dynamic before | Dynamic after |
| --- | ---: | ---: | ---: | ---: |
| OrderedLookup | 904 ± 4 | 411 ± 15 | 1261 ± 31 | 912 ± 11 |
| OrderedInsert | 1456 ± 78 | 1186 ± 103 | 1809 ± 284 | 1262 ± 108 |

Replace the filters above with
`'*DenseFixedStepBenchmarks.OrderedLookup*Slot*100000*' '*DenseFixedStepBenchmarks.OrderedInsert*Slot*100000*'`.

## Dense slot arithmetic

Compared with 71bfd80, processing overlapping dense spans directly reduced
multiplication time for 100,000 points from 757 ± 106 to 281 ± 28 µs
(fixed) and 688 ± 66 to 342 ± 25 µs (dynamic). Allocations remained
approximately 794 KiB per result. Use the filter
`'*DenseFixedStepBenchmarks.BinaryMultiply*Slot*100000*'`.

## Matching sorted keys

Compared with f269d47, checking key equality and combining matching arrays
by index reduced multiplication from 26.75 ± 2.28 to 13.52 ± 0.68 µs and
addition from 39.54 ± 1.68 to 31.79 ± 0.62 µs for 10,000 dense points.
The wide intersection control measured 33.50 ± 1.28 and 29.05 ± 0.83 µs.
It still uses the original merge loop, so treat this difference as run
variation. All three allocated 156.34 KiB. A baseline run overlapped a
build and was repeated using the previous Release library. Use the filters
`'*DenseFixedStepBenchmarks.Binary*SortedArray*10000)' '*SparseIrregularBenchmarks.BinaryAddIntersection*10000*SortedArray*Wide*'`.

### Vectorized addition

With the same three filters, using the existing span addition routine
reduced addition from 31.79 ± 0.62 µs at 9d6b7f0 to 9.93 ± 0.57 µs.
Multiplication measured 13.84 ± 0.60 µs and the wide intersection
measured 27.55 ± 1.03 µs. Allocation stayed at 156.34 KiB. These
in-process results include JIT profiling effects from the preceding
multiplication benchmark and can vary with benchmark order.

### Vectorized multiplication

Compared with 36542a5, pairwise vector multiplication reduced the matching
case from 13.84 ± 0.60 to 9.77 ± 0.46 µs. Addition measured 9.71 ± 0.46 µs.
Allocation stayed at 156.34 KiB. The wide intersection control rose from
27.55 to 32.12 µs, so we repeated that filter alone in both orders.

| Run order | Previous (µs) | Vector multiplication (µs) |
| --- | ---: | ---: |
| Previous first | 23.44 ± 0.68 | 26.70 ± 1.62 |
| Previous last | 25.95 ± 0.41 | 24.89 ± 1.15 |

The control difference reversed with run order. No consistent direction
was established for mismatched keys. This change only selects a new
operation for multiplication with identical keys.
