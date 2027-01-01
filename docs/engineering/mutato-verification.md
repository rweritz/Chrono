# Isolated Mutato Verification

`Aion.Verify` integrates **Mutato `0.9.15`** as a repository-local, isolated mutation cross-check for changed Core behavior in `src/Aion/`. It is designed as an **advisory** engineering signal that surfaces missing behavioral assertions without introducing mandatory mutation score thresholds or contaminating ordinary build, test, or NuGet packaging evidence.

## Local tool setup

Mutato `0.9.15` is pinned in `.config/dotnet-tools.json` (`rollForward: false`). Restore and verify it from the repository root:

```bash
dotnet tool restore
dotnet tool run mutato --version
```

If Mutato is not restored, `Aion.Verify` reports `[BLOCKED] mutation:mutato` with instructions to run `dotnet tool restore` instead of failing silently or falling back to a global installation.

## Isolation guarantees

1. **Explicit projects**: Mutato always targets `src/Aion/Aion.csproj` and `tests/Aion.Test/Aion.Test.csproj` in `Release` configuration (`-c Release --plain --no-history --no-precompile`).
2. **Disposable staged workspace**: Before invoking Mutato, `MutatoCheckRunner` copies the minimal Core workspace (`Directory.Build.props`, `Directory.Packages.props`, `global.json`, `.config/`, `src/Aion/`, `src/Aion.Assertions/`, `tests/Aion.Test/`, `tests/Shared/`, `verification/vectors/`, excluding `bin/`, `obj/`, and `.mutato/`) into a unique directory under `artifacts/verify-mutation-stage/<run-id>/` and deletes that directory in a `finally` block. Ordinary `src/Aion/bin/`, `tests/Aion.Test/bin/`, and packed `.nupkg` artifacts are never instrumented or reused.
3. **Bounded resources**: Each invocation uses at most **2 workers** (`--workers 2`) and a **180-second (3-minute) timeout** by default (configurable via `--mutation-timeout <seconds>`). On timeout, the entire process tree is terminated and the check reports `INCOMPLETE`.
4. **Retained artifacts**: Stdout/stderr logs (`mutato-stdout.log`, `mutato-stderr.log`), Stryker-schema JSON (`mutato-report.json`), and HTML (`mutato-report.html`) reports are written outside the disposable stage to `artifacts/verify-mutation/<run-id>/` (or `--mutation-output <dir>`) and recorded in both console and JSON reports.

## Scope selection and delegating wrappers

- **`standard` mode**: Automatically selects changed `src/Aion/**/*.cs` files from the verified git diff (narrowed to changed line spans when diff hunks are available) plus any explicit `--target <path[:start[-end]|:Symbol]>` production targets (recommended for test-only edits). Symbolic targets such as `src/Aion/Internal/Operations/NumericSpanOperations.cs:AddOperator` resolve to the matching type declaration line range.
- **`full` mode**: Completely diff-independent. Runs `mutation:mutato` only after all ordinary CI checks finish, using explicit `--target` Core paths when supplied; with no `--target`, `mutation:mutato` reports `NOT RUN` (while `mutation:stryker` evaluates the fixed diff-independent generic arithmetic operators) without consulting `git diff` or contaminating ordinary build, pack, or test evidence.

### Delegating-wrapper expansion

Public Core facade files frequently delegate arithmetic, storage, aggregation, or generation work to internal implementation files. Targeting only a thin wrapper can produce zero or trivial mutants while missing the underlying behavior. `MutatoTargetResolver` automatically follows known Core delegating wrappers:

| Wrapper file | Expanded implementation targets |
| --- | --- |
| `src/Aion/TimeSeriesMath.cs` | `src/Aion/Internal/Operations/NumericSpanOperations.cs`, `src/Aion/Internal/Storage/AdaptiveWindow.Operations.cs`, `src/Aion/Internal/Operations/SortedArrayMath.cs`, `src/Aion/Internal/Storage/SlotWindow.cs` (`Combine`/`Transform` region) |
| `src/Aion/TimeSeries.cs` | `src/Aion/TimeSeries.cs`, `src/Aion/Internal/Operations/NumericSpanOperations.cs`, `src/Aion/Internal/Storage/AdaptiveWindow.Operations.cs`, `src/Aion/Internal/Operations/SortedArrayMath.cs`, `src/Aion/Internal/Storage/SlotWindow.cs` (`Combine`/`Transform` region) |
| `src/Aion/TimeSeries.Metadata.cs` | `src/Aion/Internal/MetadataViews.cs`, `src/Aion/Internal/Operations/NumericSpanOperations.cs` |
| `src/Aion/TimeSeriesAggregation.cs` | `src/Aion/TimeSeriesAggregation.cs`, `src/Aion/Aggregators.cs`, `src/Aion/AggregationPlan.cs` |
| `src/Aion/TimeSeriesGenerator.cs` | `src/Aion/TimeSeriesGeneratorBuilder.cs`, `src/Aion/BoundedStepwiseTimeSeriesGeneratorBuilder.cs`, `src/Aion/Internal/Generation/GeneratorStrategies.cs` |

Every run reports both **actual selected sites** (normalized repo paths, line ranges, and mutant counts from Mutato's JSON report) and **known missing operators**. In particular, Mutato `0.9.15` does not mutate the generic scalar/vector `+` operators in `src/Aion/Internal/Operations/NumericSpanOperations.cs:16-17` (`AddOperator<T>`); whenever that file is in scope, `Aion.Verify` discloses the gap explicitly under `Missing op:` / `mutation.missingOperators` and complements it with the isolated Stryker.NET `5.2.0` generic arithmetic cross-check (see [Stryker.NET arithmetic cross-check](stryker-arithmetic-verification.md)).

## Clean baseline discovery comparison and outcomes

`MutatoCheckRunner` verifies Mutato's test discovery against a clean Release VSTest TRX run of `tests/Aion.Test/Aion.Test.csproj` (reusing the unfiltered `test:Aion.Test` TRX from the same `Aion.Verify` run when available, or executing a clean baseline TRX otherwise):

- Every test case identity from clean TRX `<UnitTestResult testName="..." />` is compared 1-for-1 against Mutato's `testFiles` test names.
- Methods matched by `--known-failure` are passed to Mutato via `--exclude-test` and accounted for explicitly in `discovery.excludedKnownFailureMethods` so known pre-existing environment failures do not break Mutato's baseline run while still keeping ordinary test suites `FAIL`.
- All mutation verdict buckets are reported separately in both console and JSON output: `killed`, `survived`, `uncovered`, `ignored`, `invalid`, `crashOnly`, `timeout`, and `unverified`.

| Outcome | Condition |
| --- | --- |
| `NOT RUN` | Empty Core mutation scope (no changed or targeted `src/Aion/` files). |
| `BLOCKED` | Local `mutato` tool is not restored or unavailable. |
| `INCOMPLETE` | Baseline discovery/identity mismatch, invocation timeout, missing or unparseable JSON report, unexpected Mutato exit code, or unverified mutation outcomes. |
| `REVIEW` | Verified discovery with one or more `survived`, `uncovered`, or `crashOnly` mutations (advisory; no mutation score threshold). |
| `PASS` | Verified discovery with at least one mutant and all mutations killed (`survived = 0`, `uncovered = 0`, `crashOnly = 0`, `unverified = 0`). |

## Slot-64 regression workflow and observed demonstrations

`SlotWindow<T>.Remove(long slot)` in `src/Aion/Internal/Storage/SlotWindow.cs` guards against out-of-range removals with:

```csharp
var index64 = slot - _startSlot;
if ((ulong)index64 >= (ulong)_length)
    return false;
```

Mutating `>=` to `>` on line 118 lets `slot == _startSlot + _length` (for example slot 64 on a 64-slot window covering slots 0..63) pass into `IsPresent(index)`, where `_presence[index >> 6]` indexes past the single-word bitset and throws `System.IndexOutOfRangeException`.

### 1. Ordinary regression test verification

`tests/Aion.Test/TimeSeriesTest.cs` includes the dedicated unit regression test `Remove_AtSlot64ShouldPreserveObservationsInSlots0Through63` (alongside the multi-profile property test in `tests/Aion.Test/StorageHistoryPropertyTest.cs`):

```bash
dotnet test tests/Aion.Test/Aion.Test.csproj -c Release --filter "FullyQualifiedName~Remove_AtSlot64"
```

Observed results:

- **Clean `SlotWindow.cs`**: `Passed: 4, Failed: 0, Skipped: 0` (1 unit fact in `TimeSeriesTest` + 3 storage profiles in `StorageHistoryPropertyTest`).
- **Temporarily weakened `SlotWindow.cs:118` (`>=` -> `>`)**: `Failed: 2, Passed: 2` — both `Aion.Test.TimeSeriesTest.Remove_AtSlot64ShouldPreserveObservationsInSlots0Through63` and `Aion.Test.StorageHistoryPropertyTest.Remove_AtSlot64ShouldPreserveObservationsInSlots0Through63(profile: Performance)` failed immediately with `System.IndexOutOfRangeException` at `SlotWindow<T>.IsPresent(Int32 index)` (line 424) called from `SlotWindow<T>.Remove(Int64 slot)` (line 122).
- **Restored `SlotWindow.cs`**: `git diff src/` empty, `Passed: 4, Failed: 0`.

### 2. Live `Aion.Verify standard` on `SlotWindow.cs:115-129`

```bash
dotnet tools/Aion.Verify/bin/Release/net10.0/Aion.Verify.dll standard \
  --base main \
  --target src/Aion/Internal/Storage/SlotWindow.cs:115-129 \
  --mutation-output artifacts/mutato-slot64 \
  --json artifacts/mutato-slot64/verify-report.json
```

Observed `mutation:mutato` check (Windows, .NET `10.0.405`, Mutato `0.9.15`, `--workers 2`, with the 2 pre-existing Windows calendar failures passed via `--known-failure`):

- **Outcome**: `[PASS] mutation:mutato` (`16.393s` total, `12.675s` Mutato execution)
- **Counts**: `killed=11, survived=0, uncovered=0, ignored=0, invalid=0, crashOnly=0, timeout=0, unverified=0`
- **Discovery**: `matched (1096/1096 cases; clean TRX=1106, excluded known-failure methods=2)`
- **Selected site**: `src/Aion/Internal/Storage/SlotWindow.cs:117-128 (11 mutants)`
- **Retained artifacts**: `mutato-stdout.log`, `mutato-stderr.log`, `mutato-report.json`, `mutato-report.html`
- **Disposable stage**: removed completely after completion; `src/Aion/bin/` and `tests/Aion.Test/bin/` untouched.

### 3. Live `Aion.Verify standard` on delegating wrapper `src/Aion/TimeSeriesMath.cs`

```bash
dotnet tools/Aion.Verify/bin/Release/net10.0/Aion.Verify.dll standard \
  --base main \
  --target src/Aion/TimeSeriesMath.cs \
  --mutation-output artifacts/mutato-math \
  --json artifacts/mutato-math/verify-report.json
```

Observed `mutation:mutato` check:

- **Outcome**: `[REVIEW] mutation:mutato` (`20.956s` total, `17.521s` Mutato execution)
- **Wrapper expansion**: followed `src/Aion/TimeSeriesMath.cs` to `NumericSpanOperations.cs:18-76 (21 mutants)`, `SortedArrayMath.cs:44-150 (52 mutants)`, `AdaptiveWindow.Operations.cs:16-166 (109 mutants)`, and `SlotWindow.cs:242-342 (119 mutants)` (301 mutants total).
- **Counts**: `killed=266, survived=26, uncovered=9, ignored=0, invalid=0, crashOnly=0, timeout=0, unverified=0`
- **Discovery**: `matched (1096/1096 cases; clean TRX=1106, excluded known-failure methods=2)`
- **Missing operator disclosed**: `src/Aion/Internal/Operations/NumericSpanOperations.cs:16-17 AddOperator<T> generic scalar/vector '+' operators are not mutated by Mutato 0.9.15.`

## Investigating survivors, equivalent mutants, and inconclusive runs

`mutation:mutato` findings are prompts for human or agent review—**never** add mutation-suppression pragmas, weaken assertions, or write implementation-coupled tests to inflate a percentage.

1. **Real behavioral gap (`survived` or `uncovered`)**: Inspect the surviving mutant in `mutato-report.html` or the `Survivor:` / `Uncovered:` details in the report. Write a focused behavior test through the public `TimeSeries<T>` API (like the slot-64 removal test) that fails if that invariant breaks, and re-run `Aion.Verify standard --target <file:start-end>`.
2. **Equivalent mutant**: Some optimizations (for example a SIMD fast-path guard whose scalar fallback produces bit-identical results, or a redundant bounds check) cannot be distinguished through observable behavior. Confirm equivalence by reading both branches, note why the survivor is equivalent in your PR summary, and leave production code and tests clean—do not add artificial tests against internal helpers or suppress the mutant.
3. **Known missing Mutato operator**: When `missingOperators` reports an unmutated generic arithmetic operator (such as `AddOperator<T>` `+`), inspect the companion `mutation:stryker` check (see [Stryker.NET arithmetic cross-check](stryker-arithmetic-verification.md)) and verify direct behavioral coverage in `tests/Aion.Test`.
4. **Inconclusive (`INCOMPLETE`) run**:
   - **Timeout**: Narrow `--target` with explicit line ranges (`src/Aion/.../File.cs:115-129`) or split large edits into focused checks rather than raising the timeout indefinitely.
   - **Discovery mismatch**: Inspect `missingIdentities` and `extraIdentities` in the JSON report and check `mutato-stdout.log` / `mutato-stderr.log` to resolve baseline test filtering or environment differences before treating the mutation result as valid evidence.
