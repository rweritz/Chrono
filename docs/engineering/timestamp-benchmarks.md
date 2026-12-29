# Native and NodaTime performance

## Direct Instant access

This comparison uses the original NodaTime implementation in `2f08b4b` as its baseline. Both versions use the same storage. The updated code checks the full nanosecond remainder and maps an instant directly to the owner's UTC ticks. Fixed and calendar grids resolve those ticks to slots. Irregular series use the ticks as keys.

`InstantAccessBenchmarks` inserts, reads or enumerates 8,760 observations per invocation. Hourly inputs start 4,380 hours before the Unix epoch. Irregular keys add a 17-tick increment per step to exercise fractional seconds on both sides of the epoch. Copy just `InstantAccessBenchmarks.cs` to the same project in the baseline checkout and run this command in each checkout.

```sh
dotnet run -c Release --project benchmarks/Chrono.TimeSeries.Benchmark -- \
  --filter '*InstantAccessBenchmarks*' --iterationCount 7 --warmupCount 3 \
  --iterationTime 100 --envVars DOTNET_TieredCompilation:0 --exporters json
```

Times are BenchmarkDotNet medians for the entire input. Bytes are allocated per invocation. The last column comes from a second experiment to reduce the effect of changes in host load. Both Release builds ran in separate assembly load contexts within one process pinned to one CPU with tiered compilation disabled. After four warmup pairs, each input ran for 36 pairs of 40 calls, alternating which build went first. The column reports the median of the paired percentage changes. Negative values mean less elapsed time.

| Storage | Operation | Before (µs) | After (µs) | Before (B) | After (B) | Paired time change |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| Performance | Insert | 218.10 | 196.25 | 266,935 | 266,936 | -18.2% |
| Performance | Lookup | 130.80 | 54.50 | 0 | 0 | -50.8% |
| Performance | Enumerate | 479.18 | 181.64 | 195 | 201 | -62.7% |
| Balanced | Insert | 322.03 | 257.75 | 83,293 | 83,293 | -10.6% |
| Balanced | Lookup | 226.60 | 163.33 | 0 | 0 | -20.8% |
| Balanced | Enumerate | 474.59 | 234.22 | 375 | 377 | -55.8% |
| MemoryEfficient | Insert | 360.89 | 300.71 | 83,296 | 83,293 | -16.1% |
| MemoryEfficient | Lookup | 241.10 | 172.66 | 0 | 0 | -25.7% |
| MemoryEfficient | Enumerate | 481.81 | 273.95 | 372 | 378 | -53.7% |
| Irregular | Insert | 221.70 | 253.36 | 524,857 | 524,857 | -4.0% |
| Irregular | Lookup | 583.11 | 614.02 | 0 | 0 | -0.9% |
| Irregular | Enumerate | 321.91 | 152.66 | 130 | 137 | -61.6% |

For the three regular profiles, paired insertion time fell 11–18%, lookup time fell 21–51% and enumeration time fell 54–63%. Each lookup still allocates zero bytes. Irregular enumeration improved by 62% in the paired comparison. Separate processes measured slower irregular insertion and lookup, while paired timings were within 4% of baseline. There is no clear improvement for those two operations. The two versions use the same sorted arrays and binary search.

The same paired check on `TimestampApiBenchmarks` with stride 1 measured native insertion time changes of −9.3%, +2.5% and −1.1% for Performance, Balanced and MemoryEfficient respectively. Native lookup time fell 31.4%, 9.2% and 3.2%. Shared hardware makes small differences difficult to interpret.

## Original calendar implementation

The following measurements compare the original PR revision `2f08b4b` with `main` at `1dad1f5`. They predate direct Instant access. The environment described below applies to both comparisons.

### Workload

`TimestampApiBenchmarks` processes the 2026 UTC year as doubles. Each profile uses the same keys, values and operation order. Stride 1 fills every hourly slot. Stride 2 leaves every second slot absent. Each lookup benchmark reads all present keys. Binary addition uses two independently constructed series with the same keys. All roll-ups produce daily sums. The Berlin plan measures construction separately from execution on the second series.

A live view and a snapshot each convert one complete series to the opposite timestamp API. The native column starts with a native series. The NodaTime column starts with an instant-based series.

### Reproduce

Run from the root of the checkout with the .NET 10 SDK.

```sh
dotnet run -c Release --project benchmarks/Chrono.TimeSeries.Benchmark -- \
  --filter '*TimestampApiBenchmarks*' --iterationCount 5 --warmupCount 3 \
  --iterationTime 35 --envVars DOTNET_TieredCompilation:0 --exporters json
```

For the baseline, copy the benchmark into a separate checkout of `1dad1f5`. Retain the native setup, insertion, lookup, scalar addition, series addition and UTC sum methods. Use `Period.Hour` and `Period.Day` in that revision. Omit the zone, plan and companion methods that require the new API.

BenchmarkDotNet 0.13.12 ran on Debian 13, AMD EPYC 9V74, .NET SDK 10.0.104 and .NET 10.0.4 x64 with RyuJIT. The cloud instance had a two-CPU quota. The native provider used system tzdata 2026c. NodaTime 3.3.9 used TZDB 2026f.

### What the measurements show

- **Plan reuse** saved time in all 12 Berlin comparisons. Execution took 28–55% of direct sum time for native series and 43–80% for NodaTime series. Each execution allocated about 6 KB. Direct sums also built the plan, bringing the totals to about 40 KB and 63 KB respectively. Reuse avoids mapping each nominal midnight through the provider again.
- **Point access** allocated zero bytes for either API. Across the six inputs the median NodaTime/native time ratio was 1.72 for lookups and 1.27 for inserts. Each `Instant` passes range and sub-tick precision checks and converts to native ticks. Operations on whole series use the same numeric loops and wrap the result once.
- **Views** allocated 24 bytes for a native-to-NodaTime wrapper. Returning to the native owner allocated nothing. Treat sub-nanosecond results as indistinguishable from benchmark overhead. Snapshots copied storage and allocated roughly 47–82 KB depending on profile and density.
- **Native comparisons** varied substantially between runs. The first run's median native/baseline ratios across inputs were 1.09 for inserts, 0.93 for lookup, 0.92 for scalar addition, 1.05 for series addition and 1.11 for UTC sums. Some individual timings had a standard deviation above 15% of the mean.

### Longer native comparison

To check the larger changes, repeat the command above with `--iterationCount 7 --iterationTime 100` and restrict the filter to the five shared native methods. Each cell below is the new median time divided by the baseline median for that input. Values above 1 indicate longer elapsed time.

| Profile | Density | Insert | Look up | Add scalar | Add series | UTC sum |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Performance | 100% | 1.23× | 0.98× | 1.00× | 1.06× | 0.95× |
| Performance | 50% | 1.56× | 1.10× | 1.15× | 0.86× | 1.01× |
| Balanced | 100% | 1.20× | 0.93× | 0.93× | 1.40× | 1.21× |
| Balanced | 50% | 1.19× | 1.22× | 1.31× | 1.01× | 0.93× |
| MemoryEfficient | 100% | 0.99× | 1.02× | 0.92× | 0.59× | 0.65× |
| MemoryEfficient | 50% | 0.90× | 0.89× | 1.00× | 0.98× | 1.12× |
| Median | | 1.20× | 1.00× | 1.00× | 1.00× | 0.98× |

The longer run shows the largest median increase in insertion time. A first implementation inlined calendar validation into the dispatch method, which prevented the JIT from inlining the dispatch into a regular insertion loop. Moving the sorted-storage logic to helpers restored inlining in a Release disassembly check. On the half-full Performance grid the longer run went from 156.68 to 124.92 µs, versus 80.04 µs at baseline. The shorter run went from 163.78 to 93.47 µs, versus 93.51 µs at baseline.

UTC sums and arithmetic retain the original loops. They now carry calendar and roll-up state on the result, typically adding 8 bytes per native result. Balanced dense series addition was slower in both runs. Its longer run measured 90.08 versus 64.52 µs. Other inputs changed in both directions. The added state is constant per series and does not explain the size of the timing differences. Treat these as areas to monitor on dedicated hardware.

### Measurements

Each cell gives **median microseconds per operation / allocated bytes per operation**. A dash indicates an operation unavailable on the baseline. These short measurements show the scale of the work. Run the default BenchmarkDotNet job on dedicated hardware before interpreting small timing differences.

#### Performance, 8,760 hourly observations

| Operation | Native before | Native after | NodaTime |
| --- | ---: | ---: | ---: |
| Insert all points | 123.08 / 266,905 | 228.50 / 266,927 | 260.03 / 266,955 |
| Look up all points | 81.62 / 0 | 56.71 / 0 | 152.24 / 0 |
| Add scalar | 4.18 / 71,352 | 6.19 / 71,360 | 11.31 / 71,384 |
| Add series | 9.78 / 71,353 | 15.07 / 71,361 | 12.20 / 71,387 |
| UTC daily sum | 31.55 / 3,145 | 38.20 / 3,153 | 30.49 / 3,177 |
| Berlin daily sum | — | 200.70 / 39,879 | 123.71 / 63,397 |
| Build Berlin plan | — | 160.35 / 33,780 | 41.93 / 57,274 |
| Execute Berlin plan | — | 84.03 / 6,098 | 85.58 / 6,123 |
| Live view | — | 0.0098 / 24 | 0.0011 / 0 |
| Snapshot | — | 10.88 / 71,384 | 6.33 / 71,360 |

#### Performance, 4,380 observations every two hours

| Operation | Native before | Native after | NodaTime |
| --- | ---: | ---: | ---: |
| Insert all points | 93.51 / 266,907 | 93.47 / 266,930 | 142.16 / 266,951 |
| Look up all points | 27.93 / 0 | 26.93 / 0 | 52.14 / 0 |
| Add scalar | 18.25 / 71,344 | 14.94 / 71,352 | 16.76 / 71,376 |
| Add series | 17.71 / 71,345 | 15.66 / 71,354 | 16.57 / 71,378 |
| UTC daily sum | 13.81 / 3,144 | 16.69 / 3,152 | 14.01 / 3,176 |
| Berlin daily sum | — | 116.98 / 39,837 | 66.88 / 63,291 |
| Build Berlin plan | — | 80.22 / 33,755 | 36.67 / 57,186 |
| Execute Berlin plan | — | 32.98 / 6,081 | 40.08 / 6,105 |
| Live view | — | 0.0094 / 24 | 0.0009 / 0 |
| Snapshot | — | 6.97 / 71,376 | 7.98 / 71,352 |

#### Balanced, 8,760 hourly observations

| Operation | Native before | Native after | NodaTime |
| --- | ---: | ---: | ---: |
| Insert all points | 192.24 / 82,631 | 224.77 / 82,642 | 293.62 / 82,670 |
| Look up all points | 139.24 / 0 | 124.16 / 0 | 213.90 / 0 |
| Add scalar | 16.63 / 81,536 | 19.12 / 81,544 | 17.86 / 81,569 |
| Add series | 70.61 / 82,419 | 90.99 / 82,429 | 82.10 / 82,453 |
| UTC daily sum | 47.45 / 6,273 | 56.20 / 6,281 | 59.41 / 6,306 |
| Berlin daily sum | — | 204.71 / 40,058 | 177.09 / 63,575 |
| Build Berlin plan | — | 98.21 / 33,780 | 35.46 / 57,274 |
| Execute Berlin plan | — | 111.91 / 6,276 | 104.34 / 6,299 |
| Live view | — | 0.0123 / 24 | 0.0016 / 0 |
| Snapshot | — | 25.53 / 81,569 | 22.16 / 81,545 |

#### Balanced, 4,380 observations every two hours

| Operation | Native before | Native after | NodaTime |
| --- | ---: | ---: | ---: |
| Insert all points | 127.65 / 120,520 | 156.08 / 120,529 | 152.22 / 120,555 |
| Look up all points | 64.34 / 0 | 91.45 / 0 | 107.79 / 0 |
| Add scalar | 13.35 / 46,528 | 11.62 / 46,536 | 10.23 / 46,560 |
| Add series | 25.88 / 47,377 | 31.39 / 47,386 | 28.07 / 47,410 |
| UTC daily sum | 33.75 / 6,272 | 30.43 / 6,281 | 30.41 / 6,305 |
| Berlin daily sum | — | 134.09 / 40,016 | 83.21 / 63,468 |
| Build Berlin plan | — | 85.99 / 33,755 | 31.96 / 57,186 |
| Execute Berlin plan | — | 63.51 / 6,258 | 66.87 / 6,282 |
| Live view | — | 0.0082 / 24 | 0.0010 / 0 |
| Snapshot | — | 14.88 / 46,560 | 16.80 / 46,536 |

#### MemoryEfficient, 8,760 hourly observations

| Operation | Native before | Native after | NodaTime |
| --- | ---: | ---: | ---: |
| Insert all points | 305.06 / 82,634 | 220.44 / 82,642 | 298.31 / 82,668 |
| Look up all points | 136.16 / 0 | 133.31 / 0 | 180.38 / 0 |
| Add scalar | 56.57 / 82,689 | 50.31 / 82,697 | 58.72 / 82,721 |
| Add series | 125.94 / 83,844 | 101.68 / 83,853 | 124.25 / 83,877 |
| UTC daily sum | 53.14 / 6,273 | 55.14 / 6,281 | 48.75 / 6,305 |
| Berlin daily sum | — | 202.45 / 40,055 | 132.62 / 63,574 |
| Build Berlin plan | — | 87.20 / 33,779 | 32.29 / 57,274 |
| Execute Berlin plan | — | 98.08 / 6,275 | 96.01 / 6,299 |
| Live view | — | 0.0075 / 24 | 0.0011 / 0 |
| Snapshot | — | 18.41 / 81,569 | 19.36 / 81,545 |

#### MemoryEfficient, 4,380 observations every two hours

| Operation | Native before | Native after | NodaTime |
| --- | ---: | ---: | ---: |
| Insert all points | 130.69 / 120,521 | 132.29 / 120,528 | 162.04 / 120,554 |
| Look up all points | 68.47 / 0 | 60.83 / 0 | 104.07 / 0 |
| Add scalar | 70.55 / 158,438 | 66.92 / 158,442 | 63.04 / 158,466 |
| Add series | 184.52 / 159,592 | 89.70 / 159,598 | 88.03 / 159,621 |
| UTC daily sum | 31.75 / 6,273 | 32.42 / 6,281 | 31.78 / 6,305 |
| Berlin daily sum | — | 162.85 / 40,014 | 125.14 / 63,469 |
| Build Berlin plan | — | 92.00 / 33,756 | 38.25 / 57,186 |
| Execute Berlin plan | — | 56.51 / 6,258 | 54.24 / 6,282 |
| Live view | — | 0.0082 / 24 | 0.0014 / 0 |
| Snapshot | — | 14.77 / 46,560 | 18.04 / 46,536 |
