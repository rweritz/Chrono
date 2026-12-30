# Series zone projection measurements

Issue [#126](https://github.com/rweritz/Chrono/issues/126) compares the implementation from [#125](https://github.com/rweritz/Chrono/pull/125) at `e858603` with the fused iterator. Both builds use .NET 10.0.4, SDK 10.0.104, Release, Linux x64, CPU 2 on a Xeon Platinum 8573C, and `DOTNET_TieredCompilation=0`.

Each `SeriesZoneBenchmarks` method processes the same 8,760 readings starting at midnight UTC on January 1, 2026. Irregular readings include the original 17-tick increment. The Berlin traversals consume the offset of every returned typed point. The year includes both transitions.

## Method

The initial BenchmarkDotNet runs overlapped builds and showed substantial variation even in unchanged methods. For the comparison below, I ran the benchmark methods directly in paired processes after the builds finished. Both processes used the same benchmark assembly with only the two Chrono libraries swapped. The harness alternated which version ran first over 15 pairs. For each layout the harness called `Setup()`, then invoked each method six times before timing a batch with `Stopwatch`. It kept the last result alive and measured managed bytes on the calling thread with `GC.GetAllocatedBytesForCurrentThread()` around the same batch.

| Method | Traversals per batch |
| --- | ---: |
| NativeBerlin | 45 |
| NodaBerlin, both lookups | 100 |
| NativeUtc, NodaInstant, both value reads | 120 |
| Both additions | 90 |
| Both insertions | 60 |

Times are median microseconds per traversal with the 25th and 75th percentiles in parentheses. Changes compare medians. Bytes are medians per traversal after warmup. The first native local enumeration also obtains the zone's adjustment rules, which are shared by later enumerations of that calendar.

## Berlin projections

| Storage | Method | #125 (µs) | Candidate (µs) | Change | Bytes before → after |
| --- | --- | ---: | ---: | ---: | ---: |
| Performance | NativeBerlin | 2101.5 (1994.2–2428.2) | 350.0 (280.0–415.8) | -83.3% | 208 → 208 |
| Performance | NodaBerlin | 689.9 (627.8–1009.5) | 628.8 (578.4–710.3) | -8.8% | 224 → 168 |
| Balanced | NativeBerlin | 2207.6 (2109.0–3414.3) | 358.1 (322.6–416.8) | -83.8% | 384 → 328 |
| Balanced | NodaBerlin | 746.1 (669.2–1133.9) | 674.4 (628.2–786.4) | -9.6% | 400 → 288 |
| MemoryEfficient | NativeBerlin | 2176.9 (2053.5–2661.5) | 330.7 (309.4–495.6) | -84.8% | 384 → 328 |
| MemoryEfficient | NodaBerlin | 828.2 (692.8–968.4) | 792.2 (659.1–1009.1) | -4.3% | 400 → 288 |
| Irregular | NativeBerlin | 2058.4 (1933.4–3298.6) | 359.3 (274.3–401.0) | -82.5% | 144 → 208 |
| Irregular | NodaBerlin | 654.6 (615.5–768.0) | 674.4 (583.5–873.9) | +3.0% | 160 → 168 |

The native traversal took 82–85% less time across the four layouts. NodaTime medians improved by 4–10% for regular series. The irregular result changed direction between runs. Neither Performance median reached the ticket's host-specific 300 µs native and 250 µs NodaTime targets.

### Separating lookup and construction

A diagnostic loop over precomputed hourly timestamps excluded storage and iterator work. Median times across five runs of 250 traversals each were 1,982 µs for native Berlin offset lookup, 120 µs for NodaTime offset lookup and 52 µs for reusing a NodaTime zone interval. Calling `InZone` on the same instant array and consuming offsets took 340 µs. With a known fixed offset, direct native construction took 64 µs versus 70 µs for `ToOffset`. These isolated costs are not additive.

An initial struct reader removed the intermediate tick iterator. Moving the projection into the traversal loop also removed the per-reading reader dispatch. For example, the Performance Instant median dropped from 235 to 191 µs in two exploratory five-pair runs with similar baselines (346 and 317 µs). The final version shares this loop with regular UTC projections.

### Repeatability check

A second harness loaded both versions into separate .NET assembly load contexts in one process on the same CPU. It alternated the order of 31 paired batches per method after one warmup batch per version. Each batch used six traversals for native Berlin, twelve for irregular lookups and 32 otherwise. Native Berlin was faster in all 124 comparisons. For NodaTime the median paired time changes were −0.4%, −5.6%, −6.8% and −3.1% in table order, with 17, 22, 23 and 19 wins out of 31. The Performance and irregular gains are uncertain given host variation.

## Other operations

Lookup allocations stayed at zero. The spread also affected unchanged code, including irregular lookups that appeared more than 20% slower in separate processes but changed by −0.2% and −1.2% in the paired check. Some controls still varied substantially, including irregular NodaTime addition (+22% paired median). The arithmetic and lookup implementations are unchanged. Recheck these timings on a dedicated host before treating small differences as reliable.

| Storage | Method | #125 (µs) | Candidate (µs) | Change | Bytes before → after |
| --- | --- | ---: | ---: | ---: | ---: |
| Performance | NativeUtc | 292.4 (262.1–437.0) | 236.3 (220.0–258.4) | -19.2% | 128 → 152 |
| Performance | NodaInstant | 320.9 (307.6–423.7) | 277.3 (242.2–306.4) | -13.6% | 200 → 152 |
| Performance | NativeValues | 196.1 (180.5–230.3) | 111.3 (100.7–130.4) | -43.3% | 120 → 56 |
| Performance | NodaValues | 204.5 (183.2–256.6) | 115.3 (100.4–129.6) | -43.6% | 120 → 56 |
| Performance | NativeLookup | 68.1 (56.2–106.9) | 80.8 (64.2–88.6) | +18.6% | 0 → 0 |
| Performance | NodaLookup | 87.5 (79.4–127.5) | 107.4 (81.1–133.1) | +22.7% | 0 → 0 |
| Performance | NativeAdd | 75.0 (64.9–130.2) | 94.9 (69.5–123.6) | +26.4% | 71360 → 71360 |
| Performance | NodaAdd | 80.2 (66.2–98.6) | 72.9 (60.4–106.8) | -9.1% | 71384 → 71384 |
| Performance | NativeInsert | 425.1 (365.9–715.8) | 380.2 (365.3–655.5) | -10.6% | 266880 → 266880 |
| Performance | NodaInsert | 336.8 (286.2–512.6) | 324.6 (287.4–369.0) | -3.6% | 266904 → 266904 |
| Balanced | NativeUtc | 367.8 (354.9–539.1) | 277.3 (258.4–324.8) | -24.6% | 304 → 272 |
| Balanced | NodaInstant | 399.1 (380.4–439.6) | 305.3 (276.9–402.7) | -23.5% | 376 → 272 |
| Balanced | NativeValues | 252.2 (240.9–287.9) | 253.1 (227.9–325.0) | +0.4% | 296 → 296 |
| Balanced | NodaValues | 248.1 (236.2–268.9) | 241.0 (238.5–271.0) | -2.9% | 296 → 296 |
| Balanced | NativeLookup | 190.9 (176.9–209.5) | 199.2 (182.8–238.7) | +4.3% | 0 → 0 |
| Balanced | NodaLookup | 241.3 (219.0–261.0) | 241.3 (224.9–321.9) | 0.0% | 0 → 0 |
| Balanced | NativeAdd | 161.5 (122.9–208.7) | 162.9 (153.1–183.1) | +0.9% | 82424 → 82424 |
| Balanced | NodaAdd | 201.8 (189.9–264.4) | 207.1 (174.8–251.3) | +2.6% | 82448 → 82448 |
| Balanced | NativeInsert | 491.0 (444.3–697.8) | 457.1 (429.4–597.6) | -6.9% | 82632 → 82632 |
| Balanced | NodaInsert | 527.0 (498.8–623.0) | 507.8 (466.1–698.4) | -3.7% | 82656 → 82656 |
| MemoryEfficient | NativeUtc | 350.8 (338.2–392.0) | 268.9 (244.2–402.6) | -23.3% | 304 → 272 |
| MemoryEfficient | NodaInstant | 394.8 (377.2–526.2) | 293.4 (263.1–406.5) | -25.7% | 376 → 272 |
| MemoryEfficient | NativeValues | 267.1 (243.7–298.4) | 255.7 (234.2–326.1) | -4.3% | 296 → 296 |
| MemoryEfficient | NodaValues | 264.2 (244.5–277.3) | 267.2 (240.2–314.8) | +1.1% | 296 → 296 |
| MemoryEfficient | NativeLookup | 197.0 (186.4–274.2) | 195.0 (174.3–240.5) | -1.0% | 0 → 0 |
| MemoryEfficient | NodaLookup | 245.6 (225.8–334.2) | 236.6 (221.8–358.4) | -3.6% | 0 → 0 |
| MemoryEfficient | NativeAdd | 337.6 (306.7–610.7) | 347.2 (304.7–465.6) | +2.9% | 83848 → 83848 |
| MemoryEfficient | NodaAdd | 308.6 (276.9–605.8) | 351.0 (308.7–488.9) | +13.8% | 83872 → 83872 |
| MemoryEfficient | NativeInsert | 741.4 (670.7–1135.7) | 545.6 (499.0–924.0) | -26.4% | 82632 → 82632 |
| MemoryEfficient | NodaInsert | 971.8 (615.5–1219.0) | 1029.4 (725.3–1194.7) | +5.9% | 82656 → 82656 |
| Irregular | NativeUtc | 175.4 (158.2–236.7) | 195.7 (167.0–227.0) | +11.5% | 64 → 64 |
| Irregular | NodaInstant | 266.4 (243.2–311.4) | 213.7 (172.2–272.8) | -19.8% | 136 → 152 |
| Irregular | NativeValues | 123.8 (110.3–223.7) | 126.4 (110.8–151.2) | +2.1% | 56 → 56 |
| Irregular | NodaValues | 133.1 (109.1–245.8) | 120.1 (106.8–145.4) | -9.8% | 56 → 56 |
| Irregular | NativeLookup | 1104.0 (1002.9–1252.8) | 1339.3 (1228.0–1857.7) | +21.3% | 0 → 0 |
| Irregular | NodaLookup | 1083.3 (1042.5–1408.2) | 1333.7 (1284.7–2057.4) | +23.1% | 0 → 0 |
| Irregular | NativeAdd | 43.0 (34.8–98.2) | 47.5 (31.7–110.5) | +10.4% | 140336 → 140336 |
| Irregular | NodaAdd | 39.7 (35.8–51.4) | 51.8 (42.0–65.8) | +30.4% | 140360 → 140360 |
| Irregular | NativeInsert | 594.4 (521.3–979.6) | 578.2 (437.5–820.9) | -2.7% | 525013 → 525011 |
| Irregular | NodaInsert | 507.7 (394.4–542.8) | 478.4 (400.8–588.1) | -5.8% | 525046 → 525028 |

## Trade-offs

- Each enumeration owns a copy of the projection state. Sorted and dense stores use indexed reads. Adaptive stores traverse the presence bits of each nonempty block. Gapped contiguous windows still use their existing iterator.
- Native projections use the original provider near rule boundaries, daylight transitions and the turn of the year. Outside those windows the offset cannot change before the next guard. Fixed zones with no rules need only their base offset. Very sparse traversals can incur more rule searches than dense ones.
- Native views of NodaTime zones use the exact zone interval at the requested instant. A jump can skip any number of intervening intervals. For typed NodaTime points the public constructor still checks the original zone, even when passed an offset. Looking up the interval independently would duplicate that work.
- Iterator sizes vary by layout. The fused state machine carries block traversal state even for irregular data. No traversal stores offsets alongside the observations.

To run the original BenchmarkDotNet workload separately on each revision, use the following command on an idle host.

```sh
DOTNET_TieredCompilation=0 taskset -c 2 dotnet run --project benchmarks/Chrono.TimeSeries.Benchmark -c Release -- \
  --filter '*SeriesZoneBenchmarks*' --warmupCount 4 --iterationCount 8 \
  --iterationTime 120 --launchCount 1 --exporters csv
```
