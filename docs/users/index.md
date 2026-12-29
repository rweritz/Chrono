# Chrono Documentation

Welcome to the Chrono time series library documentation. Chrono provides high-performance, generic-math time series storage, arithmetic, and aggregation for .NET 10+.

## Table of Contents

1. [Getting Started](getting-started.md) — installation, prerequisites, and your first time series
2. [Time Series Types](time-series-types.md) — factories, profiles, runs and migration
3. [Periods & Alignment](periods-and-alignment.md) — the `Granularity` enum, timestamp validation, and slot math
4. [Arithmetic Operations](arithmetic-operations.md) — binary operations between series, scalar math, missing value policies
5. [Aggregation](aggregation.md) — roll-up to coarser periods with Sum, Average, Min, Max, Count
6. [Testing Chrono Code](testing.md) — deterministic test data generators and assertion helpers from `Chrono.Testing`
7. [Benchmarks](benchmarks.md) — performance characteristics, results, and guidance
8. [Choosing a Profile](choosing-a-time-series.md) — benchmark-informed storage selection by workload shape
9. [Named series](named.md) — register numeric data and look up metadata by name or ID
10. [Formulas](formulas.md) — evaluate expressions and plan dependent calculations
11. [Chrono Workbench](workbench.md) — import CSV data, compare versions and save formulas in a local workspace
12. [NodaTime](nodatime.md) — instants, zone rules, shared views and copies

## Overview

Chrono.TimeSeries is designed for scenarios where you need to store, combine, and aggregate time-aligned numeric data — think energy metering, IoT sensor readings, financial ticks, or any domain where measurements are taken at regular or irregular intervals.

**Core design principles:**

- **Generic math everywhere** — all types are constrained to `INumber<T>`, so you can use `int`, `double`, `decimal`, or any custom numeric type
- **Explicit observations** — a gap stays absent until you write a point or fill a segment
- **Independent results** — arithmetic and aggregation produce new mutable series
- **Storage selection** — regular grids use the selected slot profile and irregular timestamps use sorted arrays

For a quick overview and benchmark summary, see the root [README](https://github.com/rweritz/Chrono).
