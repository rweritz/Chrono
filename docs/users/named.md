# Named series in Core

Use stable IDs and names to refer to numeric Chrono series. Reference only `Chrono.TimeSeries` and import the `Chrono` namespace. [Browse the catalog API](xref:Chrono.SeriesCatalog).

```csharp
using Chrono;

var load = TimeSeries<decimal>.Create(Granularity.Hour);
load[DateTimeOffset.UnixEpoch] = 4.5m;

var catalog = new SeriesCatalog<decimal>();
var meter = catalog.Add("meter_1", "Main meter", "kW", load);
var reading = catalog.GetData(catalog.Get("meter_1").Id)[DateTimeOffset.UnixEpoch];

ISeriesCatalog metadata = new SeriesCatalog([meter]);
Console.WriteLine(metadata.Get(meter.Id).Alignment); // UTC
```

Names must contain at least one non-whitespace character. Lookups use ordinal, case-sensitive comparison. Each ID and name must be unique within a catalog. Display labels may repeat. Standard periods use UTC alignment. The alignment for `Granularity.NonStandard` is `Unrestricted`.

To retain an existing ID, pass a `NamedTimeSeries<T>` containing its descriptor and matching data to `Add`. The catalog holds a reference to the original series, so later writes through the original object remain visible.

Implement `ISeriesDataSource<T>` to stream multiple series together over the half-open range `[from, to)`. A null bound leaves that end open. Include every requested ID in each `SeriesBatch<T>.Inputs` dictionary, using empty sequences for gaps. Order each sequence by strictly increasing timestamp. Keep all points at the same instant together across series, and start each new page after the last timestamp of the previous page.

## Choosing a metadata model

Use `SeriesCatalog<double>` with `new FormulaEngine(catalog)` for stable names and checked units, including empty labels. For arbitrary application properties, the core package alone provides `named.Data.WithMetadata(new { DeviceId = "Plant A/42" })`. Views retain the source and see later writes. Index them with ordinary dictionaries.

To switch to unchecked formulas, create a parameterless engine and call `engine.Register("meter_1", named.Data, named.Descriptor.Id)` for each input. Passing the existing ID preserves bindings across restarts. Omitting it generates a new ID per registration.

Formula aliases must match `[a-z][a-z0-9_]*`. When using a catalog directly with the formula engine, choose names that follow this rule. Otherwise register a separate alias for each input.
