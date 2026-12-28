# Chrono Workbench

[Run Workbench locally](../../docs/users/workbench.md) to import CSV data, define formulas and inspect published versions. For an in-memory example with no database, see the [formula package quick start](../../src/Chrono.TimeSeries.Formulas/README.md).

## Try the sample CSVs

Choose **Import CSV** once per file in [sample-data](sample-data/). Select **Hourly** for files ending in `-hourly.csv` or **Daily** for `-daily.csv`. Use **UTC** alignment for both. Give each series a distinct name, such as **Demand hourly** and **Demand daily**.

| Series | Hourly readings | Daily summary |
| --- | --- | --- |
| Electricity demand | [demand-hourly.csv](sample-data/demand-hourly.csv) | [demand-daily.csv](sample-data/demand-daily.csv) · total |
| Solar generation | [generation-hourly.csv](sample-data/generation-hourly.csv) | [generation-daily.csv](sample-data/generation-daily.csv) · total |
| Electricity price | [price-hourly.csv](sample-data/price-hourly.csv) | [price-daily.csv](sample-data/price-daily.csv) · arithmetic mean |

These files contain synthetic data for June 1–3, 2026. Map `timestamp` and `value`. Each daily row is dated at midnight UTC and summarizes the 24 hours that follow. Try subtracting daily generation from daily demand, or compare the result with a daily sum of hourly net demand.

For the [sparse data walkthrough](../../docs/users/workbench.md#compare-two-csv-files), import [load-hourly.csv](sample-data/load-hourly.csv) as **Load** and [solar-hourly.csv](sample-data/solar-hourly.csv) as **Solar**. Map `when` and `reading`. Ignore the extra `station` column in Load.

## How Workbench uses the libraries

1. [FormulaDefinitions](Chrono.Workbench.Persistence/FormulaDefinitions.cs) loads a snapshot of series metadata from PostgreSQL. It passes active IDs, aliases and periods to `FormulaEngine.FromBindings` and compiles the expression without unit checks. Editing a formula also checks the desired dependency graph with `CalculationGraph.WouldCreateCycle`.
2. [FormulaData](Chrono.Workbench.Persistence/FormulaData.cs) implements `ISeriesDataSource<double>`. It pins each dependency to a published version and reads whole timestamps in chronological pages. The same adapter serves previews and background calculations.
3. [CalculationRunner](Chrono.Workbench.Persistence/CalculationRunner.cs) restores the saved plan and streams results from `FormulaEngine.EvaluateAsync` into a candidate version. The worker handles retries, leases and atomic publication. The database tracks freshness and identifies work that is ready to run.
4. [SheetWindow](Chrono.Workbench.Persistence/SheetWindow.cs) pages through recorded timestamps using a fixed snapshot of the selected column versions.

The application owns the HTTP contract, database schema, version history and execution budgets for requests and worker jobs. The two extension packages can be used without any Workbench services.

See [release checks](../../docs/validation/README.md) to run the integration, startup and browser tests.
