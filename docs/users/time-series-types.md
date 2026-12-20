# Time Series Types

Chrono provides sparse time series and bounded stepwise time series with family-specific count and enumeration semantics.

At the shared read-only level, `IReadOnlyTimeSeries<T>` exposes `MinDate` and `MaxDate` as explicit-point bounds for compatibility-style checks. For sparse series those bounds describe the first and last stored points. For bounded stepwise series they describe the stored change-point bounds, while `LogicalRangeStart` and `LogicalRangeEnd` remain the family-specific way to talk about dense logical coverage.

## Sparse time series

Sparse time series only contain explicitly stored points. They implement `ISparseTimeSeries<T>`, expose `ExplicitPointCount`, and enumerate stored points through `GetPoints()`.

### SlotTimeSeries\<T\>

A contiguous array holds values and a bitset records which slots are present. All 11 standard periods support strict UTC alignment (the default) and `AlignMode.Truncate`.

- Reads and writes inside the allocated window use O(1) indexing by ticks or calendar months.
- Expanding the window can reallocate storage. Memory scales with the span between observations, including gaps.
- Truncation floors timestamps to the enclosing UTC bucket. Arithmetic and aggregation produce strictly aligned results.

```csharp
var samples = new SlotTimeSeries<double>(Period.FiveMinutes, capacity: 10_000);
var invoices = new SlotTimeSeries<double>(Period.Month, AlignMode.Truncate);
```

### SortedArrayTimeSeries\<T\>

Sorted parallel arrays (`long` ticks + values), with binary-search access.

- Supports all periods, including `NonStandard`
- Memory usage proportional to point count
- Canonical UTC-grid validation for every standard period

## Bounded stepwise time series

`StepwiseTimeSeries<T>` implements `IBoundedStepwiseTimeSeries<T>`. It exposes an explicit logical range through `LogicalRangeStart`, `LogicalRangeEnd`, and `LogicalSlotCount`, while stored change-points are surfaced separately through `ChangePointCount` and `GetChangePoints()`. The shared `MinDate`/`MaxDate` metadata does not replace that logical-range vocabulary; use the logical-range members when you need dense coverage semantics.

- Dense logical reads within the logical range
- Canonical compression of stored change-points
- Contiguous-only logical range expansion

## Quick Comparison

| Criterion | SlotTimeSeries | SortedArrayTimeSeries | StepwiseTimeSeries |
|---|---|---|---|
| Family | Sparse | Sparse | Bounded stepwise |
| Period support | All standard | All including NonStandard | All standard |
| Read semantics | Explicit points only | Explicit points only | Dense logical reads in logical range |
| Count surface | `ExplicitPointCount` | `ExplicitPointCount` | `LogicalSlotCount` + `ChangePointCount` |
| Enumeration surface | `GetPoints()` | `GetPoints()` | `GetChangePoints()` |
| UTC alignment | Strict or truncate | Strict for standard periods | Strict |
