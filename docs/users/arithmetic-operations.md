# Arithmetic operations

Use `+`, `-`, `*` and `/` on two series with the same granularity and numeric type, or with a scalar of that type on the right. Every operation returns an independent `TimeSeries<T>`. Calculations can be chained across profiles.

```csharp
using Aion;

var start = DateTimeOffset.UnixEpoch;
var load = TimeSeries<double>.Create(Granularity.Hour);
var solar = TimeSeries<double>.Create(Granularity.Hour, TimeSeriesProfile.Balanced);
load.SetSegment(start, start.AddHours(2), 8);
solar[start] = 3;

var scaled = (load - solar) * 2d;
Console.WriteLine(scaled[start]); // 10
Console.WriteLine(scaled.Count);  // 1
var net = TimeSeriesMath.Subtract(load, solar, MissingValuePolicy.UnionWithZero);
Console.WriteLine(net[start.AddHours(1)]); // 8
```

## Arithmetic with metadata

Two [metadata views](time-series-types.md#application-metadata) with the same numeric and metadata types support `+`, `-`, `*` and `/` in Aion and the [NodaTime preview](nodatime.md#application-metadata-preview). They require matching granularities and intersect present timestamps. Custom read-only sources must return observations from `GetUtcPoints()` in timestamp order. Results are plain series: `TimeSeries<T>` for native views, or `NodaTimeSeries<T>` for NodaTime views. Assign properties explicitly with `(load - solar).WithMetadata(new { Label = "Net" })`.

## Missing values

`TimeSeriesMath.Add`, `Subtract`, `Multiply` and `Divide` accept an optional policy for pairs. The four operators use the default policy.

| Policy | Timestamps used |
| --- | --- |
| `Intersection` (default) | Present on both sides |
| `UnionWithZero` | Present on either side, with a missing operand replaced by zero |
| `Throw` | Both timestamp sets must match or the operation throws `InvalidOperationException` |

Both inputs can be irregular. In that case timestamps match to the UTC tick. Combining different granularities, including an irregular series with a regular grid, throws `InvalidOperationException`. [Resample or aggregate](aggregation.md) explicitly first.

Arithmetic uses the operations of `T`. For example, union division can introduce a zero denominator. Integer division by zero throws, while floating-point division can produce infinity or NaN. Gaps on both sides never participate.

## Result profiles

Scalar operations retain the source profile. A pair uses `MemoryEfficient` if either operand has it, otherwise `Balanced` if either operand has it, otherwise `Performance`. This keeps mixed operations over distant observations paged. Both operand orders choose the same profile. Regular results use strict alignment.

The read-only interface exposes observations and bounds. Use the concrete `TimeSeries<T>` type when declaring operands for calculations.
