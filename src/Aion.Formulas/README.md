# Aion.Formulas

Compile expressions over named time series and evaluate them in memory or from ordered pages. The package targets .NET 10 and brings in Aion and Parlot.

```sh
dotnet add reference path/to/Aion/src/Aion.Formulas/Aion.Formulas.csproj
```

## Registering live inputs

Choose formula aliases independently of device IDs. Register the series in a loop and attach a label to the result.

```csharp
using Aion;
using Aion.Formulas;

var timestamp = DateTimeOffset.UnixEpoch;
var byDevice = new Dictionary<string, TimeSeries<double>>
{
    ["Plant A/42"] = TimeSeries<double>.Create(Granularity.Hour),
    ["Roof-7"] = TimeSeries<double>.Create(Granularity.Hour)
};
byDevice["Plant A/42"][timestamp] = 8;
byDevice["Roof-7"][timestamp] = 3;

var liveEngine = new FormulaEngine();
foreach (var (alias, key) in new[] { ("load", "Plant A/42"), ("solar", "Roof-7") })
    liveEngine.Register(alias, byDevice[key]);

var labeledNet = liveEngine.Evaluate("load - solar").WithMetadata(new { Label = "Net" });
Console.WriteLine(labeledNet[timestamp]); // 5

var liveGraph = new CalculationGraph(liveEngine);
liveGraph.Define("ratio", "load / solar");
```

Registration retains the live input. Compilation reads bindings only and excludes application metadata. The parameterless engine skips unit checks for all operators. Each `Register` returns a GUID valid for that registration. To reuse plans across restarts, save the ID and pass it back as the third argument, even if the alias changes. Aliases and IDs must each be unique.

For compilation without data, use `FormulaEngine.FromBindings([new FormulaBinding(id, "load", granularity: Granularity.Hour)])`. Pass `checkUnits: true` and supply every binding's unit for checked compilation. Evaluate with a separate ID lookup or a paged source.

## Checked registration

Supply a binding for each live input. Use the data period and a non-null unit label. An empty string is a valid label. To migrate from the catalog constructor, reuse each stored ID and choose a valid formula alias independently of the display name.

```csharp
using Aion;
using Aion.Formulas;

var at = DateTimeOffset.UnixEpoch;
var engine = new FormulaEngine(checkUnits: true);
var load = TimeSeries<double>.Create(Granularity.Hour);
load[at] = 8;
load[at.AddHours(1)] = 6;
var solar = TimeSeries<double>.Create(Granularity.Hour);
solar[at] = 3;
solar[at.AddHours(1)] = 4;
engine.Register(new FormulaBinding(Guid.NewGuid(), "load", load.Granularity, "kW"), load);
engine.Register(new FormulaBinding(Guid.NewGuid(), "solar", solar.Granularity, "kW"), solar);

var net = engine.Evaluate("load - solar");
Console.WriteLine(net[at]); // 5

var graph = new CalculationGraph(engine);
FormulaBinding netBinding = graph.Define("net", "load - solar");
graph.Define("daily", "average(net, 1d)");
Console.WriteLine(graph.Calculate()["daily"][at]); // 3.5
```

## Formula rules

- Names match `[a-z][a-z0-9_]*`. Binding resolves each name to its stable series ID.
- Arithmetic supports finite double literals, parentheses, unary signs and `+`, `-`, `*`, `/`. Results must be series. Series must share a granularity. In checked mode, addition and subtraction require matching units, including empty labels. Products and quotients of two series then require an explicit `FormulaOptions.OutputUnit`.
- `MissingValuePolicy.Intersection` skips unmatched timestamps. `UnionWithZero` fills a missing operand with zero and `Throw` reports a diagnostic. A scalar cannot create a timestamp.
- `sum`, `average`, `count`, `min` and `max` roll up to a coarser UTC grid. Empty buckets are omitted. Weeks start on Monday and cannot be rolled into months.
- Catch `FormulaException` and inspect `Diagnostic` for the source span and an optional UTC timestamp.

## Reuse and streaming

Call `engine.Compile(expression, options)` once and pass the result to `engine.Evaluate(formula)` to read current data. In-memory evaluation reads all present observations, including each slot covered by a segment. The result is an `IReadOnlyTimeSeries<double>` with the `Balanced` profile for regular grids or irregular storage for arbitrary timestamps.

The graph returns a `FormulaBinding` from `Define` and ordered lists of bindings from `Plan()` and `PlanAffected(changedIds)`. Editing a definition preserves its ID. `Calculate()` evaluates the entire graph.

For a plan compiled with `FormulaEngine.FromBindings`, use `FormulaEngine.Evaluate(compiled, id => byId[id])` to resolve live inputs by ID. The resolved period must match the binding. Implement `ISeriesDataSource<double>` to supply all requested series in chronological pages. Keep every observation at the same timestamp in one page, with empty sequences for missing inputs. `FormulaEngine.EvaluateAsync(plan, source, from, to, cancellationToken)` streams results over the half-open input range. Rollup buckets may span pages. For a window of complete output buckets, round both input bounds up using `FormulaRollups.Boundary`.

Persist `CanonicalJson` and `MissingValuePolicy` together to reload a plan using `FormulaEngine.Restore`. Store the output unit, granularity and hash separately if needed. Only restore trusted plans produced by the compiler. Compile user input against the current bindings to validate names, periods and units.
