# Share observation storage across timestamp APIs and calendar grids

This extends [ADR 0003](0003-unified-timeseries.md). Factories default to UTC. Only an explicit `timeZone` selects a provider at creation. Irregular keys stay exact and regular grids through the hour keep their UTC slots. From half-days onward, a zoned factory uses the same strict local boundaries and sorted UTC keys as a zoned roll-up.

A series retains one immutable provider across compatible arithmetic, plans, clears, live views and snapshots. Projection derives the offset at each instant without storing offsets or resolving a zone by name. Native timestamps carry that offset. NodaTime exposes a separate zoned enumeration. Internal bounds, run calculations and plan validation use UTC even if the native presentation would overflow or round an offset. Only the unrepresentable projection fails.

Both timestamp APIs expose coverage as a query over observations. A gap breaks a run, and its successor starts a new run even if the value repeats. Storage profiles leave these rules unchanged.

`TimeSeries<T>` owns native storage and dispatches numeric operations. The optional NodaTime assembly has friend access to share that owner, take snapshots and supply calendar rules. It checks the epoch, range and tick precision at its public boundary. The native package remains independent of NodaTime.

Both APIs pass UTC ticks to the same storage owner. The companion converts an `Instant` from floor seconds and the nonnegative nanosecond remainder so it can reject fractions of a tick before alignment. The owner maps ticks to regular slot numbers through `PeriodGeometry` and uses exact ticks for irregular observations and local calendar boundaries. Coverage checks use the next calendar boundary where required. This keeps live views synchronized through storage growth and avoids creating a `DateTimeOffset` for every ordinary read, write or enumerated point.

An immutable plan resolves nominal wall-clock boundaries with a specific provider. For regular inputs it records the first source slot on or after each boundary. For exact observations and calendar inputs it records UTC ticks. Execution reads present keys from the current input. Calendar outputs use sorted boundary instants and retain the provider, so they can be edited and rolled up across changes of offset. Plans take space proportional to the number of calendar buckets in the covered window. UTC and elapsed grids continue to use their implicit geometry.

The enum migration to `Granularity` leaves the property `Period` and serialized enum member names unchanged. The native and companion packages ship together because the companion consumes internal methods. CI restores standalone consumers from the packed artifacts.

[ADR 0005](0005-granularity-names.md) supersedes the decision to retain the property name in the next breaking release.

[ADR 0007](0007-series-time-zone-and-point-reads.md) supersedes the unzoned default and the separate NodaTime zoned enumeration. Every series has a time zone, and both APIs read UTC or zoned points.
