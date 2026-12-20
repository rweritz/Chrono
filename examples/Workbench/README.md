# Chrono Workbench

[Run Workbench locally](../../docs/users/workbench.md) to import CSV data, define formulas and inspect published versions. For an in-memory example with no database, see the [formula package quick start](../../src/Chrono.TimeSeries.Formulas/README.md).

## How Workbench uses the libraries

1. [FormulaDefinitions](Chrono.Workbench.Persistence/FormulaDefinitions.cs) loads a snapshot of series metadata from PostgreSQL. It creates a `SeriesCatalog` of active descriptors and calls `FormulaEngine.Compile`. Editing a formula also checks the desired dependency graph with `CalculationGraph.WouldCreateCycle`.
2. [FormulaData](Chrono.Workbench.Persistence/FormulaData.cs) implements `ISeriesDataSource<double>`. It pins each dependency to a published version and reads whole timestamps in chronological pages. The same adapter serves previews and background calculations.
3. [CalculationRunner](Chrono.Workbench.Persistence/CalculationRunner.cs) restores the saved plan and streams results from `FormulaEngine.EvaluateAsync` into a candidate version. The worker handles retries, leases and atomic publication. The database tracks freshness and identifies work that is ready to run.
4. [SheetWindow](Chrono.Workbench.Persistence/SheetWindow.cs) uses the same UTC period rules and rollup accumulator for temporary display aggregations.

The application owns the HTTP contract, database schema, version history and execution budgets for requests and worker jobs. The two extension packages can be used without any Workbench services.

See [release checks](../../docs/validation/README.md) to run the integration, startup and browser tests.
