# Changelog

## Moving from Chrono to Aion

Aion starts at 0.1.0. See the [Chrono release history](CHANGELOG-Chrono.md) for previous packages.

### Breaking changes

* Rename Chrono to Aion. Replace `Chrono.TimeSeries` with `Aion`, `Chrono.TimeSeries.NodaTime` with `Aion.NodaTime` and `Chrono.TimeSeries.Formulas` with `Aion.Formulas` in package references and imports. Rebuild consumers and update persisted type names.
* Rename the public `Period` enum to `Granularity`, preserving all member names and values. [Rebuild callers and check persisted type names](docs/users/time-series-types.md#migrating-from-the-previous-api).
* Move catalogs and streaming contracts into `Aion`. Preview users can remove the separate Named reference and use `using Aion;`. Replace `SeriesDescriptor.Period` with `SeriesDescriptor.Granularity`. Catalog names now accept any nonblank text. Formula aliases retain their lowercase ASCII syntax.
* Workbench now emits telemetry under `Aion.Workbench` with the `aion.` prefix. Update dashboards and set `AION_SCALE_DATABASE` for the scale benchmark. Existing installations keep the `chrono-workbench-data` volume.

### Shared storage

* Reuse the native storage profiles, numeric operators and UTC aggregation paths across both timestamp APIs. Add independent storage snapshots.

### Features

* Add reusable aggregation plans, local calendar roll-ups and bounded stepwise coverage.
* Add the optional `Aion.NodaTime` package with live views and snapshot conversions.
