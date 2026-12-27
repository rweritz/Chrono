# Chrono.TimeSeries.Formulas

Compile expressions over named time series and evaluate them in memory or from ordered pages. The package targets .NET 10 and brings in Chrono.TimeSeries.Named, Chrono.TimeSeries and Parlot.

```sh
dotnet add reference path/to/Chrono/src/Chrono.TimeSeries.Formulas/Chrono.TimeSeries.Formulas.csproj
```

```csharp
using Chrono.TimeSeries;
using Chrono.TimeSeries.Named;
using Chrono.TimeSeries.Formulas;

var at = DateTimeOffset.UnixEpoch;
var catalog = new SeriesCatalog<double>();
var load = TimeSeries<double>.Create(Period.Hour);
load[at] = 8;
load[at.AddHours(1)] = 6;
var solar = TimeSeries<double>.Create(Period.Hour);
solar[at] = 3;
solar[at.AddHours(1)] = 4;
catalog.Add("load", "Household consumption", "kW", load);
catalog.Add("solar", "Solar production", "kW", solar);

var engine = new FormulaEngine(catalog);
var net = engine.Evaluate("load - solar");
Console.WriteLine(net[at]); // 5

var graph = new CalculationGraph(catalog);
graph.Define("net", "load - solar");
graph.Define("daily", "average(net, 1d)");
Console.WriteLine(graph.Calculate()["daily"][at]); // 3.5
```

## Formula rules

- Names match `[a-z][a-z0-9_]*`. Binding resolves each name to its stable series ID.
- Arithmetic supports finite double literals, parentheses, unary signs and `+`, `-`, `*`, `/`. Results must be series. Series must share a period. Addition and subtraction require matching units. Products and quotients of two series require an explicit `FormulaOptions.OutputUnit`.
- `MissingValuePolicy.Intersection` skips unmatched timestamps. `UnionWithZero` fills a missing operand with zero and `Throw` reports a diagnostic. A scalar cannot create a timestamp.
- `sum`, `average`, `count`, `min` and `max` roll up to a coarser UTC grid. Empty buckets are omitted. Weeks start on Monday and cannot be rolled into months.
- Catch `FormulaException` and inspect `Diagnostic` for the source span and an optional UTC timestamp.

## Reuse and streaming

Call `engine.Compile(expression, options)` once and pass the result to `engine.Evaluate(formula)` to read current data. In-memory evaluation reads all present observations, including each slot covered by a segment. The result is an `IReadOnlyTimeSeries<double>` with the `Balanced` profile for regular periods or irregular storage for arbitrary timestamps.

The graph provides `Plan()` and `PlanAffected(changedIds)` for scheduling. `Calculate()` evaluates the entire graph.

A metadata-only `SeriesCatalog` supports compilation without fetching any points. Implement `ISeriesDataSource<double>` to supply all requested series in chronological pages. Keep every observation at the same timestamp in one page, with empty sequences for missing inputs. `FormulaEngine.EvaluateAsync(plan, source, from, to, cancellationToken)` streams results over the half-open input range. Rollup buckets may span pages. For a window of complete output buckets, round both input bounds up using `FormulaRollups.Boundary`.

Persist `CanonicalJson` and `MissingValuePolicy` together to reload a plan using `FormulaEngine.Restore`. Store the output unit, period and hash separately if needed. Only restore trusted plans produced by the compiler. Compile user input against the current catalog to validate names, periods and units.
