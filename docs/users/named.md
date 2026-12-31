# Index series by application keys

Use [WithMetadata](xref:Aion.TimeSeriesMetadata) to attach a device ID, unit or other properties. A dictionary lets your application choose the key type, comparison rules and how to handle duplicate keys. This example needs only Aion; the same pattern works with [`Instant` series in the NodaTime preview](nodatime.md#application-metadata-preview).

```csharp
using Aion;

var data = TimeSeries<double>.Create(Granularity.Hour);
data[DateTimeOffset.UnixEpoch] = 8;
var load = data.WithMetadata(new { DeviceId = "Plant A/42", Unit = "kW" });
var byDevice = new Dictionary<string, IReadOnlyTimeSeries<double>>
{
    [load.Metadata.DeviceId] = load
};

data[DateTimeOffset.UnixEpoch] = 9;
Console.WriteLine(byDevice["Plant A/42"][DateTimeOffset.UnixEpoch]); // 9
```

The view retains the source and sees later writes. Arithmetic returns plain series. Call `WithMetadata` on a result to label it.

## Calculate with an independent alias

Add Aion.Formulas for this next step. A formula alias must match `[a-z][a-z0-9_]*`. The device ID can contain spaces and punctuation. The parameterless engine ignores the application's unit property.

```csharp
using Aion.Formulas;

var engine = new FormulaEngine();
engine.Register("load", byDevice["Plant A/42"]);
var result = engine.Evaluate("load + load");
Console.WriteLine(result[DateTimeOffset.UnixEpoch]); // 18
```

## Migrate from Named series

The preview removes the Named wrappers, descriptor-based catalogs and catalog constructors. This breaks source and binary compatibility with 0.1.0. Update references to Aion and Aion.Formulas together and rebuild all dependent assemblies.

| Previous use | Replacement |
| --- | --- |
| `NamedTimeSeries<T>` and `SeriesDescriptor` | `data.WithMetadata(properties)` exposes `Data` and `Metadata`. Read the grid from `data.Granularity`. Keep persistent IDs and display names in the application. |
| `ISeriesCatalog`, `SeriesCatalog` and `SeriesCatalog<T>` | Use dictionaries keyed by application ID or name. For ordinal names, use `StringComparer.Ordinal` and `Add` to reject duplicates. Maintain a second index only if both keys are needed. |
| `new FormulaEngine(catalog)` | Use [checked registration](formulas.md#checked-registration) with the original ID, a valid alias, the data period and a unit label. Use `FormulaEngine.FromBindings(bindings, checkUnits: true)` to compile without data. |
| `new CalculationGraph(catalog)` | Pass the engine to `new CalculationGraph(engine)`. `Define` returns a `FormulaBinding`. `Plan` and `PlanAffected` return ordered lists of bindings. Use `Id` to look up display names and `Name` for the alias. |

The formula registry enforces unique IDs and aliases and checks any explicit period against the live input. Use `ISeriesDataLookup<double>.GetData` as an ID resolver for in-memory evaluation or implement `ISeriesDataSource<double>` for coordinated chronological pages. These contracts let applications fetch observations after compilation. Workbench keeps its own display names, IDs and saved plans.
