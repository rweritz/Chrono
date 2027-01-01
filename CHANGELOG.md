# Changelog

## [0.2.0](https://github.com/rweritz/aion/compare/Aion-v0.1.0...Aion-v0.2.0) (2027-01-01)


### ⚠ BREAKING CHANGES

* rename Aion assertion packages and namespaces ([#170](https://github.com/rweritz/aion/issues/170))
* **timeseries:** replace stepwise series with coverage inspection ([#142](https://github.com/rweritz/aion/issues/142))

### Features

* enforce timestamp API parity and close NodaTime gaps ([#153](https://github.com/rweritz/aion/issues/153)) ([84076e4](https://github.com/rweritz/aion/commit/84076e4837fdd25623c2502dbf52d90405d6c347))
* make UTC the default and require explicit UTC or zoned point reads ([#166](https://github.com/rweritz/aion/issues/166)) ([c3b12b9](https://github.com/rweritz/aion/commit/c3b12b9dea53d95faa1d8a61cc5cf20053977cc4))
* move time-series generators into Aion and Aion.NodaTime ([#150](https://github.com/rweritz/aion/issues/150)) ([fae9cb7](https://github.com/rweritz/aion/commit/fae9cb7bce3e176f9833cad6eab23f991274f50f))
* **postgresql:** add EF Core time series storage with chunk and point layouts ([#161](https://github.com/rweritz/aion/issues/161)) ([e3d5e5b](https://github.com/rweritz/aion/commit/e3d5e5b0d13382a7fc49dcde0a6ef8d26e6db080))
* require aligned timestamps and add UTC FloorTo helpers ([#138](https://github.com/rweritz/aion/issues/138)) ([500c4a7](https://github.com/rweritz/aion/commit/500c4a7196ffd9df54d0c9ad51421fc0d8ecc3f7)), closes [#134](https://github.com/rweritz/aion/issues/134)
* separate time-series generation from testing for native and NodaTime ([#148](https://github.com/rweritz/aion/issues/148)) ([ab963d5](https://github.com/rweritz/aion/commit/ab963d5baa5d1ecfed613aadda023934df308f0d))
* **timeseries:** replace stepwise series with coverage inspection ([#142](https://github.com/rweritz/aion/issues/142)) ([df3d685](https://github.com/rweritz/aion/commit/df3d685306e8168044e3ae9752ed6cf96550d02f))


### Bug Fixes

* **testing:** count native change points in UTC ([#149](https://github.com/rweritz/aion/issues/149)) ([1513593](https://github.com/rweritz/aion/commit/1513593f5bec0f28ab0f82e1683ab09196581ecb))


### Code Refactoring

* rename Aion assertion packages and namespaces ([#170](https://github.com/rweritz/aion/issues/170)) ([4b31af8](https://github.com/rweritz/aion/commit/4b31af842c26618893024009b1e1ea2519cf9cac)), closes [#168](https://github.com/rweritz/aion/issues/168)

## 0.1.0 (2026-12-30)


### Features

* launch Aion 0.1.0 with time series, NodaTime and formulas ([#131](https://github.com/rweritz/aion/issues/131)) ([7ce5873](https://github.com/rweritz/aion/commit/7ce5873178f6f85c222397bde6b88ead2962d672))

## Changelog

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
