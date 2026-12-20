# TimeSeriesMath benchmarks

These historical results compare `f35702b` with [PR #106](https://github.com/rweritz/Chrono/pull/106), before slot storage was unified. Both builds ran the same
[16 BenchmarkDotNet cases](https://github.com/rweritz/Chrono/blob/5492e09/benchmarks/Chrono.TimeSeries.Benchmark/ArithmeticBenchmarks.cs) in Release mode on one
AMD EPYC 9V74 host with .NET 10.0.4, SDK 10.0.104, 256-bit vectors and
workstation GC. The two runs were sequential, with no concurrent builds.

Each time is the mean for one complete operation, including the result, with
the half-width of BenchmarkDotNet's 99.9% confidence interval. Speedup is the
baseline mean divided by the new mean. Allocation is managed memory per operation.

| Case | Main (µs) | PR (µs) | Speedup | Main (KiB) | PR (KiB) |
| --- | ---: | ---: | ---: | ---: | ---: |
| StepwiseAdd | 478.30 ± 9.88 | 4.22 ± 0.15 | 113.21× | 8.58 | 8.53 |
| StepwiseScalar | 270.56 ± 12.55 | 1.99 ± 0.04 | 135.96× | 4.53 | 4.48 |
| GappedIntersection | 20.77 ± 0.40 | 3.02 ± 0.19 | 6.88× | 79.38 | 79.38 |
| GappedUnion | 34.96 ± 1.88 | 5.11 ± 0.22 | 6.85× | 79.43 | 79.43 |
| DenseMultiply | 25.81 ± 1.38 | 3.97 ± 0.24 | 6.51× | 79.48 | 79.48 |
| DenseDivide | 26.54 ± 1.81 | 4.57 ± 0.12 | 5.81× | 79.48 | 79.48 |
| DenseAdd | 4.09 ± 0.22 | 4.00 ± 0.24 | 1.02× | 79.48 | 79.48 |
| SortedAdd | 7.45 ± 0.61 | 6.33 ± 0.31 | 1.18× | 156.34 | 156.34 |
| SortedScalar | 6.75 ± 0.31 | 6.77 ± 0.29 | 1.00× | 156.34 | 156.34 |
| SortedSubtract | 31.54 ± 0.84 | 6.82 ± 0.25 | 4.63× | 156.34 | 156.34 |
| InterfaceAdd | 311.53 ± 10.14 | 12.36 ± 0.32 | 25.21× | 391.40 | 156.34 |
| InterfaceScalar | 133.66 ± 4.60 | 7.45 ± 0.49 | 17.93× | 391.22 | 156.34 |
| MixedSlots | 164.44 ± 4.45 | 23.82 ± 0.47 | 6.90× | 39.44 | 15.84 |
| MixedStepwise | 306.89 ± 18.14 | 110.24 ± 1.44 | 2.78× | 391.21 | 156.40 |
| MixedSorted | 316.13 ± 11.75 | 207.21 ± 1.76 | 1.53× | 391.34 | 156.40 |
| ExplicitSlotResult | 433.23 ± 8.77 | 4.69 ± 0.79 | 92.41× | 470.96 | 79.48 |

The timing intervals separate in 14 of 16 cases, all favoring the PR.
Dense addition and sorted scalar multiplication show no clear change.
The largest allocation reduction is for the explicit slot result, which
avoids materializing both a list of points and an intermediate sorted series.

## Workloads

All cases use `double` values on a five-minute grid of 10,000 logical slots.
Input creation and segment writes happen during setup.

- The stepwise inputs alternate every 100 slots, with the second shifted by 50 slots.
- Gapped dynamic windows have 10% and 15% occupancy with 500 overlapping points.
  Intersection adds the shared points. Union subtracts with zero for missing values.
- Dense operations use two slot series on a fixed grid. The sorted cases use the same
  sorted array for both operands or multiply it by a scalar.
- Interface addition uses dense slots and returns a sorted array.
  Interface scalar addition uses a sorted array. The explicit result case
  requests the other slot implementation as the result.
- Mixed cases pair dense slots with gapped slots from the other implementation or a dense
  sorted array, and subtract a dense sorted array from a stepwise series.

These timings describe the tested shapes and hardware. Slot results still
allocate storage for the covered range, even when few positions are populated.

## Reproduce

Use two checkouts, one for each revision. Copy `ArithmeticBenchmarks.cs` from
revision `5492e09` into the same directory on the baseline. Run the following in each
checkout separately.

```bash
dotnet run --project benchmarks/Chrono.TimeSeries.Benchmark -c Release -- \
  --filter '*ArithmeticBenchmarks*' --inProcess \
  --warmupCount 5 --iterationCount 10 --iterationTime 200
```
