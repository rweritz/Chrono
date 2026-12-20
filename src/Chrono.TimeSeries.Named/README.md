# Chrono.TimeSeries.Named

Use stable IDs and names to refer to numeric Chrono series. The library targets .NET 10 and depends only on Chrono.TimeSeries.

```csharp
using Chrono.TimeSeries;
using Chrono.TimeSeries.Named;

var load = new SortedArrayTimeSeries<decimal>(Period.Hour);
load[DateTimeOffset.UnixEpoch] = 4.5m;

var catalog = new SeriesCatalog<decimal>();
var meter = catalog.Add("meter_1", "Main meter", "kW", load);
var reading = catalog.GetData(catalog.Get("meter_1").Id)[DateTimeOffset.UnixEpoch];

ISeriesCatalog metadata = new SeriesCatalog([meter]);
Console.WriteLine(metadata.Get(meter.Id).Alignment); // UTC
```

Names match `[a-z][a-z0-9_]*` and use ordinal comparison. Each ID and name must be unique within a catalog. Display labels may repeat. Standard periods use UTC alignment. The alignment for `Period.NonStandard` is `Unrestricted`.

To retain an existing ID, pass a `NamedTimeSeries<T>` containing its descriptor and matching data to `Add`. The catalog holds a reference to the original series, so later writes through the original object remain visible.

Implement `ISeriesDataSource<T>` to stream multiple series together over the half-open range `[from, to)`. A null bound leaves that end open. Include every requested ID in each `SeriesBatch<T>.Inputs` dictionary, using empty sequences for gaps. Order each sequence by strictly increasing timestamp. Keep all points at the same instant together across series, and start each new page after the last timestamp of the previous page.
