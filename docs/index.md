---
_layout: landing
_disableNextArticle: true
title: Numeric time series for .NET
description: Store timestamped observations, combine numeric series and roll up data with Chrono for .NET 10.
---

<section class="hero">
<div>
<small>OPEN SOURCE &nbsp; / &nbsp; .NET 10</small>
<h1>Chrono</h1>
<p>Time series for .NET. Store readings, calculate across gaps and roll up observations into calendar periods.</p>
<nav aria-label="Quick links">
<a href="users/getting-started.md">Get started →</a>
<a href="xref:Chrono.TimeSeries">API reference</a>
<a href="https://github.com/rweritz/Chrono">GitHub</a>
</nav>
</div>
<img src="media/series.svg" alt="Example readings at five-minute intervals, with a gap between 09:20 and 09:30">
</section>

<div class="sample">
<div>

## From readings to totals

Record two five-minute readings and sum them into an hourly bucket. The result is **12**. Only recorded values contribute to the sum.

[Explore aggregation →](users/aggregation.md)

</div>
<div>

```csharp
using Chrono.TimeSeries;

var at = DateTimeOffset.UnixEpoch;
var load = TimeSeries<double>.Create(Granularity.FiveMinutes);
load[at] = 8;
load[at.AddMinutes(5)] = 4;

var hourly = TimeSeriesAggregation.Sum(load, Granularity.Hour);
Console.WriteLine(hourly[at]); // 12
```

</div>
</div>

## Choose your tools

- [Core](xref:Chrono.TimeSeries) stores regular and irregular observations. [Choose a storage profile](users/choosing-a-time-series.md), fill intervals and control [missing values in arithmetic](users/arithmetic-operations.md).
- [NodaTime](users/nodatime.md) provides instant-based series and local calendar totals.
- [Named](xref:Chrono.TimeSeries.Named) associates readings with IDs, labels and units. [Build a catalog](users/named.md).
- [Formulas](xref:Chrono.TimeSeries.Formulas) evaluates expressions over named inputs. [Calculate net consumption](users/formulas.md).

## Try Chrono Workbench

[Run the example application](users/workbench.md) to import CSV readings, compare versions and save formulas. Workbench uses PostgreSQL and a web client. You can use the libraries independently in memory.

<!-- demo -->

## Check the evidence

On 4,096 observations spread across 64 clusters, median hourly sums took 49 μs with Balanced and 1,456 μs with Performance. Dense data can reverse the advantage. [Reproduce the measurements](users/benchmarks.md) or [compare the C# implementation with Lean reference cases](engineering/index.md).

[Published core packages on NuGet](https://www.nuget.org/packages/Chrono.TimeSeries/) · [Release history](https://github.com/rweritz/Chrono/releases) · [Switch versions](versions.md)
