# Storage history property pilot

[StorageHistoryPropertyTest](https://github.com/rweritz/aion/blob/main/tests/Aion.Test/StorageHistoryPropertyTest.cs) replays generated pairs of regular storage histories across all nine ordered combinations of `Performance`, `Balanced` and `MemoryEfficient` on UTC `Granularity.FiveMinutes` slots. It complements the [Lean reference comparisons](index.md) by sampling broader slot windows, removals, `Optimize()` transitions and multi-block layouts against an independent dictionary model.

## Package and runner setup

- `FsCheck` `3.6.1` is pinned centrally in `Directory.Packages.props` and referenced only by `tests/Aion.Test/Aion.Test.csproj`.
- The existing `xunit` `2.4.2` and `FluentAssertions` `6.12.0` test dependencies remain unchanged.
- The property entry point is a standard discoverable xUnit `[Fact]` (`GeneratedStorageHistories_ShouldMatchIndependentExpectationsAcrossAllProfilePairs`) that runs FsCheck through `Config.QuickThrowOnFailure` and `Check.One`, avoiding any test-framework migration.

## What the suite checks

Each generated sample is an independent pair of bounded histories (up to 32 steps each) composed of `set`, `overwrite` and `remove` operations:

- **Slots**: UTC five-minute slots (`DateTimeOffset.UnixEpoch.AddMinutes(5L * slot)`), mixing general windows, 64-slot word-boundary windows (`0..63` plus `64` and `-1`), negative windows (`-140..-1`) and sparse multi-page windows (`-1100..1100`).
- **Values**: signed integers bounded to `[-1000, 1000]` so addition cannot overflow, with extra weight on stored `0` and range endpoints.
- **Independent expectations**: each history is replayed directly into a `SortedDictionary<int, int>` alongside the series. `Remove` return values are checked on every step.
- **Assertions before and after `Optimize()`**: across all nine ordered `(leftProfile, rightProfile)` pairs, the test checks `Count`, `MinDate`/`MaxDate`, ordered `GetUtcPoints()`, `TryGetValue` presence/default output and indexer reads across all touched slots, their neighbors and fixed boundary probes (`-65, -64, -63, -1, 0, 1, 63, 64, 65`).
- **Addition policies**: checks `TimeSeriesMath.Add` under `MissingValuePolicy.Intersection` (common keys only) and `MissingValuePolicy.UnionWithZero` (all observed keys, absent operand contributing `0`, stored `0` preserved as an explicit observation), both before and after optimizing inputs and results.
- **Explicit boundary regressions**: deterministic `[Theory]` fixtures cover `Remove` at slot `64` and `-1` for slots `0` and `63` (both default capacity and `capacity: 64`, across all three regular profiles), slot `63`/`64` stored-zero and gap addition across all nine profile pairs, and negative/multi-page sparse windows across all nine profile pairs.

## Running, expanding and replaying

Run the pilot in Release with the VSTest discovery guard:

```sh
dotnet build tests/Aion.Test/Aion.Test.csproj -c Release -p:TreatWarningsAsErrors=true -p:WarningsNotAsErrors=CS1591
dotnet test tests/Aion.Test/Aion.Test.csproj --no-build -c Release \
  --filter "FullyQualifiedName~StorageHistoryPropertyTest" \
  -- RunConfiguration.TreatNoTestsAsError=true
```

Two optional environment variables control sample count and deterministic replay:

| Variable | Default | Purpose |
| --- | --- | --- |
| `AION_FSCHECK_MAX_TEST` | `100` | Number of generated history pairs per run (each replayed across all 9 profile pairs). |
| `AION_FSCHECK_REPLAY` | *(unset)* | Replay seed from an FsCheck failure: `<seed>,<gamma>` or `<seed>,<gamma>,<size>` (optional outer parentheses accepted). |

Examples (bash):

```sh
# Expand sample count to 500 pairs (4,500 profile-pair replays)
AION_FSCHECK_MAX_TEST=500 dotnet test tests/Aion.Test/Aion.Test.csproj --no-build -c Release \
  --filter "FullyQualifiedName~GeneratedStorageHistories_ShouldMatchIndependentExpectationsAcrossAllProfilePairs"

# Replay a reported seed directly
AION_FSCHECK_REPLAY="1900857333478832510,12232759081967445215" \
  dotnet test tests/Aion.Test/Aion.Test.csproj --no-build -c Release \
  --filter "FullyQualifiedName~GeneratedStorageHistories_ShouldMatchIndependentExpectationsAcrossAllProfilePairs"
```

Examples (PowerShell):

```powershell
$env:AION_FSCHECK_REPLAY = "1900857333478832510,12232759081967445215"
dotnet test tests/Aion.Test/Aion.Test.csproj --no-build -c Release `
  --filter "FullyQualifiedName~GeneratedStorageHistories_ShouldMatchIndependentExpectationsAcrossAllProfilePairs"
Remove-Item Env:AION_FSCHECK_REPLAY
```

## Pilot measurements

Measured on Windows x64, .NET SDK `10.0.405`, Release configuration, branched from `4b31af8`:

| Metric | Observed value |
| --- | --- |
| Discovered cases in `StorageHistoryPropertyTest` | `22` (`1` property fact + `3` slot-64 removal fixtures + `18` 9-pair boundary fixtures) |
| Total discovered cases in `Aion.Test` | `1,105` (up from `1,083` baseline) |
| Default sample count | `100` independent history pairs (`900` profile-pair replays) |
| Clean Release duration (3 warm runs) | `546 ms` median (`516 ms`, `546 ms`, `637 ms`) |
| Expanded Release run (`AION_FSCHECK_MAX_TEST=500`) | `~1 s` (`4,500` profile-pair replays, `22/22` passed) |

## Fault-injection and seed replay evidence

Two temporary production faults were injected, falsified, replayed by exact seed and then reverted with `git checkout -- src/`:

### 1. Incorrect removal boundary (`SlotWindow.Remove`)

- **Temporary fault**: weakened `if ((ulong)index64 >= (ulong)_length)` to `>` in `src/Aion/Internal/Storage/SlotWindow.cs:118` (the [#169](https://github.com/rweritz/aion/issues/169#issuecomment-8281633098) boundary survivor).
- **Outcome**: failed `Remove_AtSlot64ShouldPreserveObservationsInSlots0Through63(Performance)`, all three `Slot63And64Boundary` pairs with `leftProfile: Performance`, and `GeneratedStorageHistories_ShouldMatchIndependentExpectationsAcrossAllProfilePairs` after `2` tests (`5` shrinks) with `IndexOutOfRangeException`.
- **Reported run seed**: `(1900857333478832510,12232759081967445215)` (direct failing-step seed `(3929899450073130541,16376607413541137627,3)`).
- **Minimized counterexample**: `Left=[]; Right=[remove(0)]` (shrunk from 30 total steps).
- **Replay verification**: setting `AION_FSCHECK_REPLAY="1900857333478832510,12232759081967445215"` reproduced the exact 2-test / 5-shrink failure and shrunk pair; setting `AION_FSCHECK_REPLAY="(3929899450073130541,16376607413541137627,3)"` failed immediately on test 1 with the same shrunk pair.

### 2. Incorrect intersection mask (`AdaptiveWindow.Combine`)

- **Temporary fault**: changed `l.Present & r.Present` to `l.Present | r.Present` for `MissingValuePolicy.Intersection` in `src/Aion/Internal/Storage/AdaptiveWindow.Operations.cs:49`.
- **Outcome**: falsified `GeneratedStorageHistories_ShouldMatchIndependentExpectationsAcrossAllProfilePairs` on test `1` (`12` shrinks) on `profiles=(Performance, Balanced)`, reporting 2 intersection points instead of an empty intersection before and after `Optimize()`.
- **Reported run seed**: `(18341454676641749223,13812677897226718181)` (direct failing-step seed `(2453295027977040114,17902583594171940907,2)`).
- **Minimized counterexample**: `Left=[set(0)=0]; Right=[set(1)=0]` (shrunk from 53 total steps).
- **Replay verification**: setting `AION_FSCHECK_REPLAY="18341454676641749223,13812677897226718181"` reproduced the exact 1-test / 12-shrink failure and minimized pair.

### Clean restoration

After restoring `src/` with `git checkout -- src/` and rebuilding in Release, all `22` cases in `StorageHistoryPropertyTest` passed (`619 ms`), and replaying both captured seeds (`1900857333478832510,12232759081967445215` and `18341454676641749223,13812677897226718181`) passed cleanly (`564 ms` and `533 ms`). No production defects were found on clean `main`; the explicit slot `63`/`64` removal and addition fixtures remain in `StorageHistoryPropertyTest` as permanent behavior regressions.
