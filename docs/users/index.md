# Aion Documentation

Welcome to the Aion time series library documentation. Aion provides high-performance, generic-math time series storage, arithmetic, and aggregation for .NET 10+.

## Table of Contents

1. [Getting Started](getting-started.md) — installation, prerequisites, and your first time series
2. [Time Series Types](time-series-types.md) — factories, profiles, runs and migration
3. [Periods & Alignment](periods-and-alignment.md) — the `Granularity` enum, timestamp validation, and slot math
4. [Arithmetic Operations](arithmetic-operations.md) — binary operations between series, scalar math, missing value policies
5. [Aggregation](aggregation.md) — roll-up to coarser periods with Sum, Average, Min, Max, Count
6. [Testing Aion code](testing.md) — static and fluent assertions from `Aion.Assertions`
7. [Benchmarks](benchmarks.md) — performance characteristics, results, and guidance
8. [Choosing a Profile](choosing-a-time-series.md) — benchmark-informed storage selection by workload shape
9. [Application keys](named.md) — index live views and choose formula aliases
10. [Formulas](formulas.md) — evaluate expressions and plan dependent calculations
11. [Aion Workbench](https://github.com/rweritz/aion-workbench-example) — import CSV data, compare versions and save formulas in a local workspace
12. [NodaTime](nodatime.md) — instants, zone rules, shared views and copies
13. [Generating time series](generation.md) — deterministic native and NodaTime generators (preview)

## Overview

Aion is designed for scenarios where you need to store, combine, and aggregate time-aligned numeric data — think energy metering, IoT sensor readings, financial ticks, or any domain where measurements are taken at regular or irregular intervals.

**Core design principles:**

- **Generic math everywhere** — all types are constrained to `INumber<T>`, so you can use `int`, `double`, `decimal`, or any custom numeric type
- **Explicit observations** — a gap stays absent until you write a point or fill a segment
- **Independent results** — arithmetic and aggregation produce new mutable series
- **Storage selection** — regular grids use the selected slot profile and irregular timestamps use sorted arrays

For a quick overview and benchmark summary, see the root [README](https://github.com/rweritz/aion).
