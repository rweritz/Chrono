# Changelog

## Unreleased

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

## [0.3.0](https://github.com/rweritz/Chrono/compare/Chrono.TimeSeries-v0.2.0...Chrono.TimeSeries-v0.3.0) (2026-05-23)


### Features

* implement bounded stepwise time series split ([#17](https://github.com/rweritz/Chrono/issues/17)) ([27eb297](https://github.com/rweritz/Chrono/commit/27eb297a8cb4bd4d2f27c5bca0c93438e2903fe4))

## [0.2.0](https://github.com/rweritz/Chrono/compare/Chrono.TimeSeries-v0.1.0...Chrono.TimeSeries-v0.2.0) (2026-03-31)


### Features

* initial Chrono.TimeSeries implementation ([ce7e313](https://github.com/rweritz/Chrono/commit/ce7e3134652fc91355fb68434e1e92ad96e831fe))


### Bug Fixes

* **ci:** use simple release type for release-please ([#5](https://github.com/rweritz/Chrono/issues/5)) ([1d20704](https://github.com/rweritz/Chrono/commit/1d20704d8bf70ffc33f93c11f77018bee1315f55))
