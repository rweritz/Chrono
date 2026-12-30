# Choosing a profile

Choose the timestamp semantics first. If observations arrive at arbitrary instants and must retain their exact timestamps, use `TimeSeries<T>.CreateIrregular()`. A standard period defaults to a UTC grid. Supply a [series time zone](aggregation.md#local-calendars-and-reusable-plans) to align half-days and larger periods to local boundaries. All three regular profiles support the same point edits, gaps, range operations, runs and arithmetic.

| Workload | Start with | What to watch |
| --- | --- | --- |
| Dense measurements with frequent reads, changes or vector arithmetic | `Performance` | Capacity covers the distance between the earliest and latest slots, including gaps. Prepending can shift the window. |
| Regular observations with gaps, repeated values or bursts of edits | `Balanced` | Each occupied page needs block metadata. Call `Optimize()` after shuffled writes or bulk changes. |
| Long constant spans or strict limits on retained buffers after edits | `MemoryEfficient` | Eager compaction can increase transient allocation and CPU time, especially during random edits. |
| Exact event times with no regular period | `CreateIrregular()` | Binary search takes logarithmic time. Inserting in the middle moves the tail of both arrays. Grid-only operations require explicit bucketing. |

## How value distribution affects storage

The default `Performance` profile uses a contiguous array and one presence bit per slot. With capacity reserved for 4,096 doubles, the two array payloads total 33,280 bytes, regardless of occupancy.

Adaptive profiles divide the grid into 64-slot blocks in pages of 1,024 slots. They allocate pages only where there are observations. A presence mask records gaps independently from the values. Blocks can hold one constant, a sparse array, run values, a small dictionary or 64 dense values.

- In an ordered load, both adaptive profiles compact the previous block when advancing. `Balanced` can leave edited blocks expanded. `MemoryEfficient` also repacks random edits and stores a full uniform page in one block.
- For 4,096 identical doubles the measured array payloads were 3,300 bytes for `Balanced` and 420 bytes for `MemoryEfficient`. With a different value in every slot both grew to 36,068 bytes.
- For 64 scattered observations across 65,536 slots, sorted arrays used 1,024 bytes. The paged profiles needed about 31 KiB and the contiguous window needed 520 KiB. Choose an irregular series only if giving up the grid contract fits the application.

Use [the full measurements](https://github.com/rweritz/Chrono/blob/main/benchmarks/Chrono.TimeSeries.Benchmark/ProfileResults.md) to compare lookup, edits, arithmetic, aggregation and enumeration on the closest data shape. The [benchmark guide](benchmarks.md) explains how to rerun the comparison.
