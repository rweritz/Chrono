# Unify observations and select storage at creation

This decision supersedes [ADR 0001](0001-stepwise-timeseries-abstraction.md) and [ADR 0002](0002-compatibility-and-specialized-timeseries-operations.md). Repeated values and gaps can coexist on the same grid. Requiring callers to choose separate classes for those cases made point counts, missing data and mixed arithmetic depend on the chosen representation.

The public mutable series is `TimeSeries<T>`. A point assignment always writes one observation. Explicit half-open segment writes describe continuous coverage on a regular grid. Removing a point always opens a gap. A run is a view over observations and has no independent lifetime. Applications that require bounded coverage enforce their bounds separately.

The factory uses sorted UTC ticks for irregular instants. Regular periods use contiguous or adaptive slots according to a creation profile. Arithmetic requires matching periods and returns a new series, choosing the more compact profile for mixed pairs. Irregular rollups target a paged grid to handle distant observations. The [migration guide](../users/time-series-types.md#migrating-from-the-previous-api) describes the source-breaking changes.
