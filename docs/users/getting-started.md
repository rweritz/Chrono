# Getting Started

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/) or later
- C# 12+ (required for `INumber<T>` generic math)

## Installation

This guide uses unreleased APIs. For NuGet installation, use the [stable guide](https://rweritz.github.io/Chrono/users/getting-started.html). For preview, run these commands from a clone of main.

```sh
dotnet new console -o Quickstart
dotnet add Quickstart reference src/Chrono.TimeSeries/Chrono.TimeSeries.csproj
```

Replace Quickstart/Program.cs with the C# blocks below, in order. Run `dotnet run --project Quickstart` from the repository root. See [the series API](xref:Chrono.TimeSeries.TimeSeries%601) for more operations.

```csharp
using Chrono.TimeSeries;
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

Use `GetPoints()` to read observations in UTC order.

```csharp
foreach (var point in series.GetPoints())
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
