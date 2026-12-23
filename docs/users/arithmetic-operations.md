# Arithmetic Operations

The `TimeSeriesMath` static class provides element-wise arithmetic between two time series, as well as scalar operations. All operations return a **new** series — inputs are never mutated.

## Binary Operations

Combine two series of the same numeric type and period, point by point. The [C# operators](../../README.md#arithmetic-operators) call the methods below with the default intersection policy.

```csharp
var a = new SlotTimeSeries<double>(Period.Hour);
var b = new SlotTimeSeries<double>(Period.Hour);

var t0 = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
var t1 = t0.AddHours(1);

a[t0] = 10; a[t1] = 20;
b[t0] = 3;  b[t1] = 7;

var sum  = TimeSeriesMath.Add(a, b);       // [13, 27]
var diff = TimeSeriesMath.Subtract(a, b);  // [7, 13]
var prod = TimeSeriesMath.Multiply(a, b);  // [30, 140]
var quot = TimeSeriesMath.Divide(a, b);    // [3.33..., 2.857...]
```

### Available Operations

| Method | Operation |
|---|---|
| `TimeSeriesMath.Add(left, right)` | `left + right` |
| `TimeSeriesMath.Subtract(left, right)` | `left - right` |
| `TimeSeriesMath.Multiply(left, right)` | `left * right` |
| `TimeSeriesMath.Divide(left, right)` | `left / right` |

All binary operations require both series to have the **same `Period`**. Mismatched periods throw `InvalidOperationException`.

## Scalar Operations

Apply a scalar to every value in a series:

```csharp
var series = new SlotTimeSeries<double>(Period.FiveMinutes);
var t = new DateTimeOffset(2024, 6, 1, 0, 0, 0, TimeSpan.Zero);
series[t] = 10;
series[t.AddMinutes(5)] = 20;

var doubled  = TimeSeriesMath.Multiply(series, 2.0);  // [20, 40]
var shifted  = TimeSeriesMath.Add(series, 5.0);        // [15, 25]
var reduced  = TimeSeriesMath.Subtract(series, 5.0);   // [5, 15]
var halved   = TimeSeriesMath.Divide(series, 2.0);     // [5, 10]
```

| Method | Operation |
|---|---|
| `TimeSeriesMath.Multiply(series, scalar)` | Each value × scalar |
| `TimeSeriesMath.Add(series, scalar)` | Each value + scalar |
| `TimeSeriesMath.Subtract(series, scalar)` | Each value − scalar |
| `TimeSeriesMath.Divide(series, scalar)` | Each value ÷ scalar |

Use a concrete series on the left and a scalar on the right, as in `series - 5.0`. The methods also accept `IReadOnlySparseTimeSeries<T>` and `IBoundedStepwiseTimeSeries<T>` inputs.

## Family-Level Overloads

The abstraction split is reflected in the math API:

- `IReadOnlySparseTimeSeries<T>` inputs produce sparse `SortedArrayTimeSeries<T>` results that preserve explicit point presence.
- Mixed `IReadOnlySparseTimeSeries<T>` × `IBoundedStepwiseTimeSeries<T>` inputs also produce sparse `SortedArrayTimeSeries<T>` results. Default cross-family arithmetic only evaluates sparse timestamps, so bounded stepwise inputs contribute values at those timestamps without densifying sparse gaps.
- `IBoundedStepwiseTimeSeries<T>` inputs produce `StepwiseTimeSeries<T>` results that preserve dense logical reads across the resulting logical range.

For bounded stepwise series, `MissingValuePolicy.UnionWithZero` requires overlapping or directly contiguous logical ranges. Disconnected logical ranges throw instead of inventing values across a gap.

## Explicit Specialization APIs

Default arithmetic keeps the compatibility result matrix intact, but you can explicitly request a target family through `Try...As...` helpers:

```csharp
IReadOnlyTimeSeries<int> left = new SortedArrayTimeSeries<int>(Period.FiveMinutes);
IReadOnlyTimeSeries<int> right = new SlotTimeSeries<int>(Period.FiveMinutes);

if (TimeSeriesMath.TryAddAsSlotTimeSeries(left, right, out var slotResult, MissingValuePolicy.UnionWithZero))
{
    // slotResult is a SlotTimeSeries<int>
}
```

Available binary specialization targets:

- `TryAddAsSlotTimeSeries`, `TrySubtractAsSlotTimeSeries`, `TryMultiplyAsSlotTimeSeries`, `TryDivideAsSlotTimeSeries`
- `TryAddAsBoundedStepwiseTimeSeries`, `TrySubtractAsBoundedStepwiseTimeSeries`, `TryMultiplyAsBoundedStepwiseTimeSeries`, `TryDivideAsBoundedStepwiseTimeSeries`

These helpers return `false` instead of changing semantics when the requested target family is not valid for the arithmetic result. Examples:

- slot specialization accepts every standard period and fails for `Period.NonStandard`
- bounded stepwise specialization fails for sparse-result arithmetic
- sparse targets fail for bounded stepwise result semantics

## Missing Value Policy

When two series don't have values at exactly the same timestamps, the `MissingValuePolicy` controls behavior:

```csharp
public enum MissingValuePolicy
{
    Intersection,    // Only compute where BOTH series have values (default)
    UnionWithZero,   // Compute everywhere, treating missing values as zero
    Throw            // Throw if either series is missing a value
}
```

### Intersection (Default)

Only timestamps where **both** series have a value produce a result. Other timestamps are omitted:

```csharp
var a = new SortedArrayTimeSeries<double>(Period.Hour);
var b = new SortedArrayTimeSeries<double>(Period.Hour);

a[t0] = 10;  a[t1] = 20;  // a has t0, t1
b[t1] = 4;   b[t2] = 8;   // b has t1, t2

var result = TimeSeriesMath.Add(a, b, MissingValuePolicy.Intersection);
// Result has only t1: value = 24
```

### UnionWithZero

Every timestamp from **either** series produces a result. Missing values are treated as zero:

```csharp
var result = TimeSeriesMath.Add(a, b, MissingValuePolicy.UnionWithZero);
// Result has t0, t1, t2:
//   t0 = 10 + 0  = 10
//   t1 = 20 + 4  = 24
//   t2 =  0 + 8  =  8
```

### Throw

Raises `InvalidOperationException` if any timestamp exists in one series but not the other:

```csharp
// Throws because t0 is in 'a' but not 'b'
var result = TimeSeriesMath.Add(a, b, MissingValuePolicy.Throw);
```

## How storage affects arithmetic

The overload you call determines the result type. Two concrete slot inputs return a slot result. Passing the same inputs through `IReadOnlySparseTimeSeries<T>` returns a sorted array. The interface overload can still use the dense slot calculation when the windows line up. An explicit `Try...As` request for a slot result can also use the slot calculation directly when both operands are slot series.

- **Dense slots and aligned sorted arrays** use contiguous values. On supported hardware, `Vector<T>` accelerates addition, subtraction and multiplication for supported types, and division for `float` and `double`. Scalar operations use the same vector loops. Other numeric types and remaining elements use ordinary arithmetic.
- **Gapped slots** use the presence bits to select populated positions in groups of 64. The result still reserves storage for the slot range. For very wide gaps, consider sorted arrays.
- **Bounded stepwise series** compute a new value when either input changes or enters or leaves its logical range. The result keeps its required endpoints and combines adjacent runs with equal values. For two built-in stepwise series, the work grows with the number of change points.
- **Mixed inputs** use explicit sparse timestamps. Intersections with slot storage can look up those timestamps directly. Mixing a sparse series and a stepwise series never fills the gaps between sparse points.

See the [arithmetic benchmark results](../../benchmarks/Chrono.TimeSeries.Benchmark/ArithmeticResults.md) for measured runtimes and allocations.

## SortedArray Series Operations

All binary and scalar operations also work with `SortedArrayTimeSeries<T>`:

```csharp
var a = new SortedArrayTimeSeries<int>(Period.FiveMinutes);
var b = new SortedArrayTimeSeries<int>(Period.FiveMinutes);

a[t0] = 2;
b[t1] = 3;

var union = TimeSeriesMath.Add(a, b, MissingValuePolicy.UnionWithZero);
// t0 = 2, t1 = 3

var scaled = TimeSeriesMath.Multiply(a, 10);
// t0 = 20
```

The sparse merge algorithm uses a two-pointer walk over the sorted tick arrays, producing results in O(n + m) time where n and m are the sizes of the two input series.
