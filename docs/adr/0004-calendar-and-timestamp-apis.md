# Share observation storage across timestamp APIs and calendar grids

This extends [ADR 0003](0003-unified-timeseries.md). The native factory and storage profiles keep their UTC behavior. A bounded series adds an inclusive coverage invariant over the same slots. It validates expansion and exposes change-points derived from runs. Its storage cost depends on covered pages and their encodings. Mixed arithmetic can return sparse observations, while bounded results must be nonempty and contiguous.

`TimeSeries<T>` owns native storage and dispatches numeric operations. The optional NodaTime assembly has friend access to share that owner, take snapshots and supply calendar rules. It checks the epoch, range and tick precision at its public boundary. The native package remains independent of NodaTime.

An immutable plan resolves nominal wall-clock boundaries with a specific provider. For regular inputs it records the first source slot on or after each boundary. For exact observations and calendar inputs it records UTC ticks. Execution reads present keys from the current input. Calendar outputs use sorted boundary instants and retain the provider, so they can be edited and rolled up across changes of offset. Plans take space proportional to the number of calendar buckets in the covered window. UTC and elapsed grids continue to use their implicit geometry.

The enum migration to `Granularity` leaves the property `Period` and serialized enum member names unchanged. The native and companion packages ship together because the companion consumes internal methods. CI restores standalone consumers from the packed artifacts.
