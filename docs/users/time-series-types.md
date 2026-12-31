# Creating and using a time series

`TimeSeries<T>` stores numeric observations in UTC order. It supports value types implementing `INumber<T>`, including `int`, `double` and `decimal`. Use the same class for regular and irregular data.

```csharp
using Aion;

var fast = TimeSeries<double>.Create(granularity: Granularity.Hour);
Granularity grid = fast.Granularity; // Hour
var meters = TimeSeries<double>.Create(Granularity.FiveMinutes, TimeSeriesProfile.Balanced);
var tariff = TimeSeries<decimal>.Create(Granularity.Hour, new TimeSeriesOptions
{
    Profile = TimeSeriesProfile.MemoryEfficient,
    Capacity = 8760
});
var events = TimeSeries<double>.CreateIrregular(capacity: 500);
```

[Choose a profile](choosing-a-time-series.md) based on the distribution of values, length of gaps and frequency of edits. Capacity is an initial hint in slots or irregular observations. It never limits future growth. The default profile is `Performance`. All regular series require aligned timestamps. Use [explicit flooring](periods-and-alignment.md#migrating-to-explicit-flooring) to select a containing UTC slot.

`Granularity.NonStandard` selects internal sorted arrays regardless of the supplied profile. Use `CreateIrregular()` for this case. UTC and elapsed grids select internal slot storage. Zoned calendar grids retain the exact UTC starts of their buckets. A profile changes the storage cost and preserves the same observations.

Pass `timeZone:` to `Create` or `CreateIrregular` to select a [series time zone](aggregation.md#local-calendars-and-reusable-plans). Neither the host zone nor the offset of a write changes it. Two offsets representing one instant address one observation.

In the preview, omitting the zone or supplying a UTC-equivalent zone gives `CalendarId == "UTC"`, a null `CalendarVersion` and the API's own UTC `TimeZone`. All of these series use the same grid and can be combined in arithmetic. `CalendarId` is never null.

Views and copies in the other API, such as `AsNodaTimeSeries()`, `ToNodaTimeSeries()` and the reverse `AsDateTimeOffsetSeries()`, keep a non-UTC zone's original rules, ID and version. `TimeZone` returns the typed rules only in the API that owns that zone type and is null in the other one. A converted zone or a zone looked up by the same name could disagree with the retained rules, so Aion does not supply one. Writes, roll-ups, coverage checks and `GetZonedPoints()` still use the retained rules, and returning to the original API restores `TimeZone`. Use `CalendarId` to identify the zone. See [NodaTime interop](nodatime.md).

## Observations and gaps

- An indexer assignment or `Set(timestamp, value)` writes one observation. Writing the same timestamp again replaces the previous value.
- `Count` counts present observations, including zeroes. In the preview, read them in timestamp order with `GetUtcPoints()` for +00:00 timestamps or `GetZonedPoints()` for offsets in the series time zone. `GetValues()` skips timestamps. A series is not enumerable itself.
- Use `TryGetValue` to distinguish a gap from a stored zero. The indexer throws `KeyNotFoundException` on a gap. Regular grids reject misaligned timestamps even on reads.
- `MinDate` and `MaxDate` describe the earliest and latest present observations. Both throw `InvalidOperationException` for an empty series.
- `Remove` returns whether the observation existed. `RemoveSegment(start, end)` deletes all observations in a half-open interval, including on irregular series. `Clear()` removes everything.

## Application metadata

Call `data.WithMetadata(properties)` on any `IReadOnlyTimeSeries<T>` to obtain a `TimeSeries<T, TMetadata>`. The core package supports records, anonymous types, dictionaries and value types. Use an ordinary dictionary keyed by any application identifier to organize views.

In the [NodaTime preview](nodatime.md#application-metadata-preview), the same call on any `IReadOnlyNodaTimeSeries<T>` returns a `NodaTimeSeries<T, TMetadata>` with `Instant` timestamps. Both views implement their original read contract.

```csharp
var data = TimeSeries<decimal>.Create(Granularity.Hour);
var device = data.WithMetadata(new { Key = "Plant A/42" });
var tagged = data.WithMetadata(new Dictionary<string, string> { ["room"] = "lab" });
data[DateTimeOffset.UnixEpoch] = 5m; // Both views now read 5.
```

Attaching metadata does not enumerate or copy observations. `Data` returns the exact source, and the read-only view sees later writes to it. Reference-type metadata is shared, so mutations to the dictionary remain visible. Value types are stored by value. See how to [index live views by application key](named.md).

## Segments and runs

```csharp
var start = DateTimeOffset.UnixEpoch;
tariff.SetSegment(start, start.AddDays(1), 0.19m);
tariff.RemoveSegment(start.AddHours(8), start.AddHours(10));

Console.WriteLine(tariff.Count); // 22
foreach (var run in tariff.GetRuns())
    Console.WriteLine($"{run.StartInclusive:HH:mm} to {run.EndExclusive:HH:mm} at {run.Value}");
// 00:00 to 08:00 at 0.19
// 10:00 to 00:00 at 0.19
```

`SetSegment` fills every regular slot from the start up to, but excluding, the end. Writes can be disjoint. Both segment methods require a positive interval after [alignment](periods-and-alignment.md). A gap ends a run even when the next value is identical. If the boundary after the final observation exceeds the supported date range, the last run has a null `EndExclusive`.

An irregular timestamp has no defined next slot. `SetSegment` and `GetRuns` throw `NotSupportedException` on irregular series. Aggregate events onto a regular grid when you need these operations.

## Compaction and diagnostics

Call `Optimize()` after bulk edits to repack adaptive blocks or trim irregular arrays. It leaves the contiguous window unchanged. You can continue editing afterwards. Built-in numeric compression preserves distinctions such as signed zero, NaN payloads and decimal scale. Unknown numeric structs use dense or sparse values without deduplication.

`GetStatistics()` reports the number of allocated blocks by encoding. One uniform page stored as a single constant block contributes one physical block. `BufferBytes` counts block, mask, timestamp, selector and value array payloads at capacity. Object headers, the page directory and cached page keys are excluded. The [benchmark matrix](benchmarks.md) also counts the directory and key arrays.

## Inspecting coverage

Use these checks on any regular profile in Aion or [Aion.NodaTime](nodatime.md). The tariff above has two missing hours.

```csharp
Console.WriteLine(tariff.IsContiguous); // False
var gap = tariff.GetGaps().Single();
Console.WriteLine($"{gap.StartInclusive:HH:mm} to {gap.EndExclusive:HH:mm}"); // 08:00 to 10:00
Console.WriteLine(tariff.GetChangePoints().Count()); // 2, one at each run start
tariff.SetSegment(gap.StartInclusive, gap.EndExclusive, 0.25m);
Console.WriteLine(tariff.HasCompleteCoverage(start, start.AddDays(1))); // True
Console.WriteLine(tariff.GetChangePoints().Count()); // 3
```

- `IsContiguous` is true for a nonempty series with every slot from the first through the last observation present. A single observation qualifies.
- `HasCompleteCoverage(start, end)` checks the requested half-open interval, including any part outside the observed range. It uses the same alignment and positive length rules as `SetSegment`.
- `GetGaps()` enumerates maximal missing intervals between observations. Each includes its start and excludes its end. Empty and single-point series have no internal gaps.
- `GetChangePoints()` returns the first observation of each constant run. An observation after a gap starts a run even when the value repeats. The last observation appears only if it starts a run.

Zero is a present value. Local calendars use real boundaries, so a skipped date creates no gap. Irregular series have no expected spacing and throw `NotSupportedException` for all four checks.

## Migrating from the previous API

The preview removes `StepwiseTimeSeries<T>`, `NodaStepwiseTimeSeries<T>` and their specialized interfaces and overloads. Use `TimeSeries<T>.Create` or `NodaTimeSeries<T>.Create` and fill the desired interval with `SetSegment`. This is a breaking change. Disjoint edits, removals and empty or gapped results are valid. `Clear()` empties the series. To restore a default value, explicitly fill the interval again.

### Use Granularity throughout the preview API

Upgrading from Aion 0.1.0 breaks source and binary compatibility. Update all Aion packages together and rebuild dependent libraries, applications, plugins and tests. The old members have no aliases.

| Previous API | Preview API |
| --- | --- |
| `series.Period`, `binding.Period` | `series.Granularity`, `binding.Granularity` |
| `plan.SourcePeriod`, `plan.TargetPeriod` | `plan.SourceGranularity`, `plan.TargetGranularity` |
| `formula.OutputPeriod`, `FormulaRollups.TargetPeriod(...)` | `formula.OutputGranularity`, `FormulaRollups.TargetGranularity(...)` |
| Named arguments `period:`, `targetPeriod:`, `expectedPeriod:` | `granularity:`, `targetGranularity:`, `expectedGranularity:` |
| `WithPeriod`, `HavePeriod`, `HasPeriod` | `WithGranularity`, `HaveGranularity`, `HasGranularity` |
| `PeriodGrid`, `PeriodGrid.AddPeriods(...)` | `GranularityGrid`, `GranularityGrid.AddIntervals(...)` |
| `PeriodGrid.FloorToBucket(timestamp, period)` | `timestamp.FloorTo(granularity)` or `GranularityGrid.FloorTo(timestamp, granularity)` |

Implement `Granularity Granularity { get; }` in custom implementations and test doubles of `IReadOnlyTimeSeries<T>` and `IReadOnlyNodaTimeSeries<T>`. Return `Granularity.NonStandard` for irregular timestamps. Update reflection lookups and map any persisted `Period` fields explicitly if your serializer derives names from properties. Workbench keeps its existing field names, canonical formula JSON and revision hashes. Enum values, time zones and `NodaTime.Period` are unchanged.

### Choose UTC or zoned point reads (preview)

`GetPoints()` and direct enumeration of a series are removed without an alias, so every caller states which timestamps it reads. This is a source and binary break for callers and for custom implementations of the read contracts.

| Previous use | Preview replacement |
| --- | --- |
| Native `series.GetPoints()` | `series.GetZonedPoints()`, which returns the same local offsets |
| NodaTime `series.GetPoints()` | `series.GetUtcPoints()`, which returns the same `Instant` readings |
| `foreach (var point in series)` in either API | `foreach (var point in series.GetUtcPoints())` |
| Implementing `GetPoints()` in a custom `IReadOnlyTimeSeries<T>` or `IReadOnlyNodaTimeSeries<T>` | Implement `GetUtcPoints()`; `GetZonedPoints()` and `GetValues()` are derived from it |

Native enumeration returned the same points as `GetPoints()`, so code that relied on local offsets from `foreach` on a zoned native series should use `GetZonedPoints()` instead. Both readers are lazy and preserve observation order.

### Reading zoned timestamps

Native zoned results now return the local date and offset at each instant. This affects `MinDate`, `MaxDate`, `GetZonedPoints()`, run endpoints and change points. For example, a Berlin day previously displayed as March 28 at 23:00 UTC now starts at March 29 at 00:00 +01:00. The instant is unchanged. Check serializers, date grouping and code that compares clock fields.

Use `GetUtcPoints()` for the previous zero-offset timestamps or `GetValues()` to skip timestamp conversion. Both are lazy and preserve observation order, including zeros. Native local reads throw `ArgumentException` or a derived exception if the local date overflows or the offset exceeds ±14 hours or includes seconds. UTC and value enumeration remain available, including on read-only views. The [NodaTime API](nodatime.md) keeps `Instant` and offers `GetZonedPoints()` for local readings.

### Recognize the canonical UTC calendar

Replace checks for a null `CalendarId` with checks for `"UTC"`. Custom read-only sources default to UTC without implementing calendar members. To declare a different zone, supply its identifier and the typed `TimeZone` rules.

### Rename the enum and rebuild

Replace the `Chrono.TimeSeries` package and its import with `Aion`. Use `Aion.NodaTime` and `Aion.Formulas` for the optional packages and their namespaces. Remove any separate Named reference. Replace [Named catalogs with application dictionaries](named.md#migrate-from-named-series). Rebuild consumers after changing these references.

Replace references to the type `Chrono.TimeSeries.Period` with `Aion.Granularity`. For example, use `TimeSeries<int>.Create(Granularity.Hour)`. `NodaTime.Period` can now be used alongside Aion without an alias.

This is a source and binary break. Upgrade dependent Aion packages together and rebuild all callers, including plugins and test assemblies. The [member names](periods-and-alignment.md) and integer values 0 through 11 are unchanged, including `QuaterHour` and `QuaterYear`. Validate stored numeric and string enum values. Check serializers, schemas, reflection and configuration for fully qualified or assembly-qualified type names and migrate those references before reading existing data.

### Moving from older storage-specific classes

The unified factory replaces the former profile-specific constructors. Use the following equivalents for explicit observations.

| Previous use | Replacement |
| --- | --- |
| `new SlotTimeSeries<T>(period)` | `TimeSeries<T>.Create(granularity)` |
| `new SortedArrayTimeSeries<T>(Granularity.NonStandard)` | `TimeSeries<T>.CreateIrregular()` |
| Sorted arrays with an aligned period | `TimeSeries<T>.Create(granularity, TimeSeriesProfile.Balanced)` for a gapped grid |
| Converting bounded stepwise coverage to editable observations | `TimeSeries<T>.Create(granularity, TimeSeriesProfile.MemoryEfficient)` followed by explicit segment writes |
| `ExplicitPointCount` or `LogicalSlotCount` | `Count` for the number of observations |
| Change points with an extra end marker | `GetChangePoints()` for run starts and `MaxDate` for the last observation of a nonempty series |
| Mutable or family-specific interfaces | `TimeSeries<T>` for creation, editing and calculations, or `IReadOnlyTimeSeries<T>` for reading |
| `AionSeriesShape` in test generators | [Use `WithProfile` for regular data and `Granularity.NonStandard` for irregular fixtures](generation.md) |
| Specialized result conversion methods | [Arithmetic](arithmetic-operations.md) and [aggregation](aggregation.md) return `TimeSeries<T>` directly |

To migrate a constant bounded range with an inclusive last timestamp, advance the last timestamp one grid interval with `GranularityGrid.AddIntervals(last, granularity)` before calling `SetSegment`. If that boundary exceeds the date range, fill up to the last timestamp and set that final point separately. For a history of changes, fill each interval up to the next change. A point write never carries a value forward. Check required intervals with `HasCompleteCoverage` and enforce any fixed outer limits in the application.
