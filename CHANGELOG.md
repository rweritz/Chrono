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

## [0.4.0](https://github.com/rweritz/Chrono/compare/Aion-v0.3.0...Aion-v0.4.0) (2026-12-30)


### ⚠ BREAKING CHANGES

* rename Chrono to Aion across packages, Workbench and tooling ([#129](https://github.com/rweritz/Chrono/issues/129))
* simplify Chrono namespaces and include named series in Core ([#128](https://github.com/rweritz/Chrono/issues/128))
* **timeseries:** add DST-aware aggregation and NodaTime series with Granularity ([#123](https://github.com/rweritz/Chrono/issues/123))
* **timeseries:** unify series creation and storage profiles ([#112](https://github.com/rweritz/Chrono/issues/112))
* **timeseries:** unify slot series and align weekly rollups to Monday ([#107](https://github.com/rweritz/Chrono/issues/107))

### Features

* add typed series metadata and independent formula aliases ([#119](https://github.com/rweritz/Chrono/issues/119)) ([d07296c](https://github.com/rweritz/Chrono/commit/d07296cf3539ebd29070111016186b800050b0ce))
* **benchmarks:** add scenario benchmark suite ([#48](https://github.com/rweritz/Chrono/issues/48)) ([9088737](https://github.com/rweritz/Chrono/commit/9088737b3bc1400263bcc30936aa118a7d405bc4)), closes [#41](https://github.com/rweritz/Chrono/issues/41) [#42](https://github.com/rweritz/Chrono/issues/42) [#43](https://github.com/rweritz/Chrono/issues/43) [#44](https://github.com/rweritz/Chrono/issues/44) [#45](https://github.com/rweritz/Chrono/issues/45) [#46](https://github.com/rweritz/Chrono/issues/46) [#47](https://github.com/rweritz/Chrono/issues/47)
* implement bounded stepwise time series split ([#17](https://github.com/rweritz/Chrono/issues/17)) ([27eb297](https://github.com/rweritz/Chrono/commit/27eb297a8cb4bd4d2f27c5bca0c93438e2903fe4))
* initial Chrono.TimeSeries implementation ([ce7e313](https://github.com/rweritz/Chrono/commit/ce7e3134652fc91355fb68434e1e92ad96e831fe))
* rename Chrono to Aion across packages, Workbench and tooling ([#129](https://github.com/rweritz/Chrono/issues/129)) ([1d36fe9](https://github.com/rweritz/Chrono/commit/1d36fe9ac57e72026e28d31c49cfb2a4818c6308))
* simplify Chrono namespaces and include named series in Core ([#128](https://github.com/rweritz/Chrono/issues/128)) ([a97c681](https://github.com/rweritz/Chrono/commit/a97c681c6b3efffa5b65da5013960ee85bb197ef))
* **testing:** add Chrono.Testing package ([#36](https://github.com/rweritz/Chrono/issues/36)) ([93d301a](https://github.com/rweritz/Chrono/commit/93d301a7baf636fc00de2203bc9bf32a2551a4cf)), closes [#8](https://github.com/rweritz/Chrono/issues/8) [#28](https://github.com/rweritz/Chrono/issues/28) [#29](https://github.com/rweritz/Chrono/issues/29) [#30](https://github.com/rweritz/Chrono/issues/30) [#31](https://github.com/rweritz/Chrono/issues/31) [#32](https://github.com/rweritz/Chrono/issues/32) [#33](https://github.com/rweritz/Chrono/issues/33)
* **timeseries:** add DST-aware aggregation and NodaTime series with Granularity ([#123](https://github.com/rweritz/Chrono/issues/123)) ([5c12b63](https://github.com/rweritz/Chrono/commit/5c12b6303d19f8c0a6ac7514cdb9280e32065232))
* **timeseries:** expose series time zones and local timestamps ([#125](https://github.com/rweritz/Chrono/issues/125)) ([ffa95ab](https://github.com/rweritz/Chrono/commit/ffa95ab7474fcd4ff1dee5846b42880d199d0696))
* **timeseries:** extract named series and formula libraries from Workbench ([#104](https://github.com/rweritz/Chrono/issues/104)) ([8a0dffd](https://github.com/rweritz/Chrono/commit/8a0dffd5d57a983d8c0e88ace1f88599c67f5567))
* **timeseries:** support direct arithmetic operators on numeric series ([#111](https://github.com/rweritz/Chrono/issues/111)) ([c1174d0](https://github.com/rweritz/Chrono/commit/c1174d00f6447c2ac7b6d8e9b385473fb2557e94))
* **timeseries:** unify series creation and storage profiles ([#112](https://github.com/rweritz/Chrono/issues/112)) ([84a75c7](https://github.com/rweritz/Chrono/commit/84a75c7c82a9bb5a3523324f182fb8c315a0ddb7))
* **timeseries:** unify slot series and align weekly rollups to Monday ([#107](https://github.com/rweritz/Chrono/issues/107)) ([1a2f163](https://github.com/rweritz/Chrono/commit/1a2f1635951493334c29c46052f62530c5059f70))
* unify compatibility and specialization operations ([#34](https://github.com/rweritz/Chrono/issues/34)) ([6e52bbc](https://github.com/rweritz/Chrono/commit/6e52bbca9a191b6e5530dc219a63c9b58fe62b84))
* **workbench:** add manual series entry, readable formula names and docs themes ([#120](https://github.com/rweritz/Chrono/issues/120)) ([fe4afe8](https://github.com/rweritz/Chrono/commit/fe4afe846608fab8d1b2aa391145770b0c05bea7))
* **workbench:** complete v1 and validate release workloads ([#101](https://github.com/rweritz/Chrono/issues/101)) ([be7a896](https://github.com/rweritz/Chrono/commit/be7a896c2ce0780eeb87d83b37562170738367f2)), closes [#89](https://github.com/rweritz/Chrono/issues/89) [#90](https://github.com/rweritz/Chrono/issues/90) [#91](https://github.com/rweritz/Chrono/issues/91) [#92](https://github.com/rweritz/Chrono/issues/92) [#93](https://github.com/rweritz/Chrono/issues/93) [#94](https://github.com/rweritz/Chrono/issues/94) [#95](https://github.com/rweritz/Chrono/issues/95) [#96](https://github.com/rweritz/Chrono/issues/96) [#97](https://github.com/rweritz/Chrono/issues/97) [#79](https://github.com/rweritz/Chrono/issues/79)
* **workbench:** launch Aspire and import sparse series into a saved sheet ([#98](https://github.com/rweritz/Chrono/issues/98)) ([1cacbb4](https://github.com/rweritz/Chrono/commit/1cacbb43451d42b6c13a87ae031590bbd98df415)), closes [#80](https://github.com/rweritz/Chrono/issues/80) [#81](https://github.com/rweritz/Chrono/issues/81) [#82](https://github.com/rweritz/Chrono/issues/82)
* **workbench:** preview formulas and publish calculated versions ([#99](https://github.com/rweritz/Chrono/issues/99)) ([f0dc607](https://github.com/rweritz/Chrono/commit/f0dc607d835c86680a5d17736b0b5544b2385f4d)), closes [#83](https://github.com/rweritz/Chrono/issues/83) [#84](https://github.com/rweritz/Chrono/issues/84)
* **workbench:** remove Grid and temporary Roll-up views ([#121](https://github.com/rweritz/Chrono/issues/121)) ([1dad1f5](https://github.com/rweritz/Chrono/commit/1dad1f5aec202fb3aa47285315de53bd818de351))
* **workbench:** version sources and propagate changes through formulas ([#100](https://github.com/rweritz/Chrono/issues/100)) ([ea39d44](https://github.com/rweritz/Chrono/commit/ea39d444f6b23d5b94eb36ca4b302407e89f62f0)), closes [#85](https://github.com/rweritz/Chrono/issues/85) [#86](https://github.com/rweritz/Chrono/issues/86) [#87](https://github.com/rweritz/Chrono/issues/87) [#88](https://github.com/rweritz/Chrono/issues/88)


### Bug Fixes

* **ci:** use simple release type for release-please ([#5](https://github.com/rweritz/Chrono/issues/5)) ([1d20704](https://github.com/rweritz/Chrono/commit/1d20704d8bf70ffc33f93c11f77018bee1315f55))
* **testing:** complete PRD assertion and generator contracts ([#40](https://github.com/rweritz/Chrono/issues/40)) ([b141c1c](https://github.com/rweritz/Chrono/commit/b141c1cee9ff9c9d2a852fb40bafef614f45d5ee)), closes [#8](https://github.com/rweritz/Chrono/issues/8) [#28](https://github.com/rweritz/Chrono/issues/28) [#29](https://github.com/rweritz/Chrono/issues/29) [#30](https://github.com/rweritz/Chrono/issues/30) [#31](https://github.com/rweritz/Chrono/issues/31) [#32](https://github.com/rweritz/Chrono/issues/32) [#33](https://github.com/rweritz/Chrono/issues/33)


### Performance Improvements

* execute bounded stepwise math over change-point runs ([#73](https://github.com/rweritz/Chrono/issues/73)) ([5ae01a9](https://github.com/rweritz/Chrono/commit/5ae01a92155360dc827ae6c56e759c89e1208b76)), closes [#53](https://github.com/rweritz/Chrono/issues/53)
* **formulas:** evaluate batches with TimeSeriesMath ([#105](https://github.com/rweritz/Chrono/issues/105)) ([f35702b](https://github.com/rweritz/Chrono/commit/f35702b5237d7e97189405f5bca5677289686668))
* **timeseries:** accelerate sorted arrays, slot operations and aggregation ([#103](https://github.com/rweritz/Chrono/issues/103)) ([938b6ee](https://github.com/rweritz/Chrono/commit/938b6eef4ffa79a7d1992124455fa753887aa10a))
* **timeseries:** aggregate bounded stepwise series over change-point runs ([#110](https://github.com/rweritz/Chrono/issues/110)) ([1ab0b57](https://github.com/rweritz/Chrono/commit/1ab0b576afee508323a5144a85fb3dac62a96cb9))
* **timeseries:** specialize arithmetic for slot, sorted and stepwise storage ([#106](https://github.com/rweritz/Chrono/issues/106)) ([5492e09](https://github.com/rweritz/Chrono/commit/5492e09367fd1416e5f1c06a3f722181d14f8804))
* **timeseries:** speed up local timestamp projection ([#127](https://github.com/rweritz/Chrono/issues/127)) ([5cd4434](https://github.com/rweritz/Chrono/commit/5cd4434a29790c9f61b258f9c6dc1edbc625c1a3))

## [0.3.0](https://github.com/rweritz/Chrono/compare/Chrono.TimeSeries-v0.2.0...Chrono.TimeSeries-v0.3.0) (2026-05-23)


### Features

* implement bounded stepwise time series split ([#17](https://github.com/rweritz/Chrono/issues/17)) ([27eb297](https://github.com/rweritz/Chrono/commit/27eb297a8cb4bd4d2f27c5bca0c93438e2903fe4))

## [0.2.0](https://github.com/rweritz/Chrono/compare/Chrono.TimeSeries-v0.1.0...Chrono.TimeSeries-v0.2.0) (2026-03-31)


### Features

* initial Chrono.TimeSeries implementation ([ce7e313](https://github.com/rweritz/Chrono/commit/ce7e3134652fc91355fb68434e1e92ad96e831fe))


### Bug Fixes

* **ci:** use simple release type for release-please ([#5](https://github.com/rweritz/Chrono/issues/5)) ([1d20704](https://github.com/rweritz/Chrono/commit/1d20704d8bf70ffc33f93c11f77018bee1315f55))
