---
_layout: landing
_disableNextArticle: true
title: Numeric time series for .NET
description: Store timestamped observations, combine numeric series and roll up data with Aion for .NET 10.
---

<section class="hero">
<div>
<small>OPEN SOURCE &nbsp; / &nbsp; .NET 10</small>
<h1>Aion</h1>
<p>Time series for .NET. Store readings, calculate across gaps and roll up observations into calendar periods.</p>
<nav aria-label="Quick links">
<a href="users/getting-started.md">Get started →</a>
<a href="xref:Aion">API reference</a>
<a href="https://github.com/rweritz/aion">GitHub</a>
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
using Aion;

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

- [Core](xref:Aion) stores regular and irregular observations. [Choose a storage profile](users/choosing-a-time-series.md), fill intervals and control [missing values in arithmetic](users/arithmetic-operations.md).
- [NodaTime](users/nodatime.md) provides instant-based series and local calendar totals.
- [Generation (preview)](users/generation.md) creates repeatable observations without test dependencies.
- [Application metadata](users/named.md) lets you index live series by device ID or another application key.
- [Formulas](xref:Aion.Formulas) evaluates expressions over named inputs. [Calculate net consumption](users/formulas.md).
- [PostgreSQL storage (preview)](users/postgresql.md) keeps series in your EF Core context. [Choose a layout](users/postgresql.md#choose-a-layout).

## Try Aion Workbench

[Run the example application](https://github.com/rweritz/aion-workbench-example) to import CSV readings, compare versions and save formulas. Workbench uses PostgreSQL and a web client. You can use the libraries independently in memory.

<!-- demo -->

## Check the evidence

On 4,096 observations spread across 64 clusters, median hourly sums took 49 μs with Balanced and 1,456 μs with Performance. Dense data can reverse the advantage. [Reproduce the measurements](users/benchmarks.md) or [compare the C# implementation with Lean reference cases](engineering/index.md).

[Aion on NuGet](https://www.nuget.org/packages/Aion/) · [Release history](https://github.com/rweritz/aion/releases) · [Switch versions](versions.md)
