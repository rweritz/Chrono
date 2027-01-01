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

Pass `timeZone:` to `Create` or `CreateIrregular` to select a [series time zone](aggregation.md#local-calendars-and-reusable-plans). In the preview, omitting the zone, passing null or supplying a zone with UTC rules gives you the canonical UTC grid and preserves the selected profile on regular series. These series can participate in arithmetic together. They report `CalendarId` of `"UTC"`, null `CalendarVersion` and `TimeZoneInfo.Utc` or `DateTimeZone.Utc` as `TimeZone`. Neither the host zone nor the offset of a write changes it. Two offsets representing one instant address one observation.

Live views and copies between the native and [NodaTime APIs](nodatime.md) keep the original rules, zone name (`CalendarId`) and rule version when available (`CalendarVersion`). For non-UTC rules, `TimeZone` is null in the other API because the same name can identify different rules. Zoned reads and roll-ups still use the original rules. Converting back restores the original zone object. UTC always exposes the current API's UTC zone.

## Observations and gaps

- An indexer assignment or `Set(timestamp, value)` writes one observation. Writing the same timestamp again replaces the previous value.
- `Count` counts present observations, including zeroes. In the preview, `GetUtcPoints()`, `GetZonedPoints()` and `GetValues()` lazily enumerate present observations in instant order.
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

Implement `Granularity Granularity { get; }` in custom implementations and test doubles of `IReadOnlyTimeSeries<T>` and `IReadOnlyNodaTimeSeries<T>`. Return `Granularity.NonStandard` for irregular timestamps. Update reflection lookups and map any persisted `Period` fields explicitly if your serializer derives names from properties. Workbench keeps its existing field names, canonical formula JSON and revision hashes. Enum values and `NodaTime.Period` are unchanged.

### Reading zoned timestamps

The preview removes `GetPoints()` and direct enumeration of a series. Choose a reader before using `foreach` or LINQ. To preserve the timestamps that Aion 0.1.0 returned, use the following replacements.

| Aion 0.1.0 | Preview | Timestamp |
| --- | --- | --- |
| Native `series.GetPoints()` | `series.GetZonedPoints()` | `DateTimeOffset` with the series offset |
| NodaTime `series.GetPoints()` | `series.GetUtcPoints()` | `Instant` |
| Native `foreach (var point in series)` | `foreach (var point in series.GetZonedPoints())` | `DateTimeOffset` with the series offset |
| NodaTime `foreach (var point in series)` | `foreach (var point in series.GetUtcPoints())` | `Instant` |

For UTC in either API, use `foreach (var point in series.GetUtcPoints())`. Native UTC timestamps have offset +00:00. NodaTime's `GetZonedPoints()` returns points with `ZonedDateTime` timestamps. For example, [Berlin midnight on March 29](aggregation.md#local-calendars-and-reusable-plans) is March 28 at 23:00 UTC. Choose the appropriate date before grouping by day.

Native local reads throw `ArgumentException` or a derived exception if the local date overflows or the offset exceeds ±14 hours or includes seconds. Use `GetUtcPoints()` or `GetValues()` in those cases.

For custom read-only sources, implement `GetUtcPoints()` in ascending instant order instead of `GetPoints()`. The interfaces derive `GetZonedPoints()` and `GetValues()` from it. UTC sources can omit the zone members. For a non-UTC zone, implement both `CalendarId` and `TimeZone`. Return the zone’s ID and its matching rules. If you supply only a non-UTC ID, `TimeZone` defaults to null and the default zoned reader throws `NotSupportedException` when enumerated.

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
