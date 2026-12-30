# Use Granularity for the observation grid

[ADR 0004](0004-calendar-and-timestamp-apis.md) kept the property name `Period` when the enum became `Granularity` to avoid ambiguity with `NodaTime.Period`. That left two public names for the same grid choice. The next breaking release uses `Granularity` for that choice in both timestamp APIs, formula bindings, plans, named arguments and testing helpers. A grid can advance by multiple intervals, so the UTC helper becomes `GranularityGrid.AddIntervals`.

The [migration guide](../users/time-series-types.md#migrating-from-the-previous-api) covers the source and binary break. Keeping aliases would perpetuate the ambiguity, including for reflection and property-based serializers.

Storage, calendar semantics, enum spellings and values stay fixed. Workbench continues to project the grid into its existing `period` fields. The formula compiler explicitly emits `Period` in the version 1 revision hash input so previously saved plans keep their identities.
