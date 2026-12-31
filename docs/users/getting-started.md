# Getting Started

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/) or later
- C# 12+ (required for `INumber<T>` generic math)

## Installation

Create a console project and install Aion from NuGet.

```sh
dotnet new console -o Quickstart
dotnet add Quickstart package Aion --version 0.1.0
```

For a source build, replace the package command with `dotnet add Quickstart reference src/Aion/Aion.csproj` from the repository root.

Replace Quickstart/Program.cs with the C# blocks below, in order. Run `dotnet run --project Quickstart` from the directory containing Quickstart. See [the series API](xref:Aion.TimeSeries%601) for more operations.

```csharp
using Aion;
```

## Your First Time Series

### Creating a series and adding data

```csharp
// A sparse 5-minute interval series of doubles
var series = TimeSeries<double>.Create(Granularity.FiveMinutes);

var start = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
series[start] = 10.0;
series[start.AddMinutes(5)] = 20.0;
series[start.AddMinutes(10)] = 30.0;

Console.WriteLine(series.Count); // 3
Console.WriteLine(series.MinDate);            // 2024-01-01T00:00:00+00:00
Console.WriteLine(series.MaxDate);            // 2024-01-01T00:10:00+00:00
```

`MinDate` and `MaxDate` are available on the shared read-only contract for explicit-point bounds metadata.

### Reading values

```csharp
// Indexer access (throws KeyNotFoundException if not present)
double value = series[start];

// Safe access
if (series.TryGetValue(start, out double v))
    Console.WriteLine(v);
```

### Enumerating observations

A series is not enumerable itself. In the preview, choose the timestamps you want: `GetUtcPoints()` returns observations at +00:00, and `GetZonedPoints()` returns the same instants with the offset of the series time zone. Both read in timestamp order. This series uses UTC, so both give the same output.

```csharp
foreach (var point in series.GetUtcPoints())
    Console.WriteLine($"{point.Timestamp:O} => {point.Value}");
```

Use a half-open segment to assign a value to multiple slots. Removing the middle observation creates a gap between equal runs.

```csharp
series.SetSegment(start, start.AddMinutes(15), 10.0);
series.Remove(start.AddMinutes(5));
Console.WriteLine(series.Count); // 2

foreach (var run in series.GetRuns())
    Console.WriteLine($"{run.StartInclusive:O} to {run.EndExclusive:O} = {run.Value}");
```

### Removing values

```csharp
bool removed = series.Remove(start);
series.Clear(); // Remove all entries
```

## Next Steps

- Learn about [Time Series Types](time-series-types.md) to choose the right storage for your use case
- See [Periods & Alignment](periods-and-alignment.md) for period options and timestamp rules
- Explore [Arithmetic Operations](arithmetic-operations.md) and [Aggregation](aggregation.md)
