# Stryker.NET Generic Arithmetic Cross-Check

Aion cross-checks generic `INumber<T>` scalar and `Vector<T>` arithmetic operators using a locally pinned **Stryker.NET `5.2.0`** tool (`dotnet-stryker`) executed through `Aion.Verify`.

This cross-check is **advisory** and uses **no mutation score threshold**. Every surviving or uncovered in-scope arithmetic mutation is reported as `REVIEW` so reviewers inspect concrete operators rather than chasing a numeric percentage.

## Local tool setup

`dotnet-stryker` `5.2.0` is pinned in `.config/dotnet-tools.json` alongside `docfx` (`rollForward: false`). Restore local tools before running `standard` or `full` verification:

```bash
dotnet tool restore
dotnet tool list --local
```

> **CLI quirk in Stryker.NET `5.2.0`**: Do not pass `--version` to probe the tool; `-v|--version` is Stryker's dashboard version option and fails with `Missing value for option 'version'`. `Aion.Verify` probes availability with `dotnet tool run dotnet-stryker -- --help` and returns `BLOCKED` if the local tool is not restored.

## Isolation and invocation constraints

`StrykerArithmeticCheckRunner` runs Stryker.NET strictly inside a disposable copy of the minimal project graph (`Directory.Build.props`, `Directory.Packages.props`, `global.json`, `README.md`, `.config/`, `src/Aion`, `src/Aion.Assertions`, `tests/Aion.Test`, `tests/Shared`, and `verification/vectors`) created under `artifacts/stryker/<runId>/workspace`.

- Working directory: `<isolatedWorkspace>/tests/Aion.Test`
- Explicit flags:
  - `--skip-version-check`
  - `--configuration Release`
  - `--concurrency 2` (at most 2 parallel test sessions)
  - `--project Aion.csproj --test-project Aion.Test.csproj`
  - `--mutate <dynamic-span>` (one per selected operator site)
  - `--reporter Json --reporter Html --reporter ClearText --output <artifactRoot>/output`
- Timeout ceiling: **180 seconds** (3 minutes) per invocation; on timeout, the entire process tree is terminated and the check reports `INCOMPLETE`.
- Cleanup: `<isolatedWorkspace>` is deleted in `finally`; console logs, baseline TRX, `mutation-report.json`, and `mutation-report.html` are retained under `artifacts/stryker/<runId>/`. Ordinary repository `bin/`, `obj/`, and NuGet package outputs are never modified.

## Dynamic wrapper and character-offset span resolution

`StrykerSpanResolver` never relies on hardcoded historical character offsets. On every run it reads the current text of `src/Aion/Internal/Operations/NumericSpanOperations.cs` (supporting both LF and CRLF line endings) and computes exact 0-based exclusive-end `{start..end}` spans covering the scalar `Apply(T left, T right)` and vector `Apply(Vector<T> left, Vector<T> right)` methods of each generic operator struct (`AddOperator<T>`, `SubtractOperator<T>`, `MultiplyOperator<T>`, `DivideOperator<T>`):

- Excluding `CanVectorize => true` avoids reporting an equivalent optimization survivor when `true` is mutated to `false`.
- Delegating wrappers (`src/Aion/TimeSeriesMath.cs`, `src/Aion/TimeSeries.cs`, `src/Aion/TimeSeries.Metadata.cs`, `src/Aion.NodaTime/NodaTimeSeriesMath.cs`, `src/Aion.NodaTime/NodaTimeSeries.cs`, `src/Aion.NodaTime/NodaTimeSeries.Metadata.cs`) and arithmetic storage/operation files (`NumericSpanOperations.cs`, `SortedArrayMath.cs`, `AdaptiveWindow.Operations.cs`, `AdaptiveBlock.cs`, `SlotWindow.cs`) automatically resolve to the corresponding `NumericSpanOperations.cs` operator spans.
- Optional `:OperatorName` target suffixes (for example `--target src/Aion/Internal/Operations/NumericSpanOperations.cs:AddOperator` or `--target src/Aion/TimeSeriesMath.cs:AddOperator`) narrow the run to a single operator struct while keeping the scope nonempty.
- In `standard` mode, non-arithmetic changes resolve to an empty scope and emit `NOT RUN` without invoking Stryker.
- In `full` mode, `Aion.Verify` runs an advisory cross-check across all four generic operators and reports it separately as `mutation:stryker`.

## Test discovery reconciliation (`[Theory]` row multiplicity)

Stryker.NET's `mutation-report.json` lists one entry per executed xUnit test case under `testFiles.*.tests`, using bare method names without `[Theory]` parameter display suffixes, whereas VSTest TRX files include parameter display strings such as `MethodName(arg: 1)`.

To ensure Stryker executed the complete test suite:

1. `StrykerArithmeticCheckRunner` runs Stryker first on the pristine isolated workspace so Buildalyzer's simulated design-time build succeeds and populates `testFiles`.
2. It clears the isolated workspace's `bin/` and `obj/` directories and runs a clean Release VSTest TRX baseline (`dotnet test Aion.Test.csproj -c Release -m:1 --logger trx`).
3. `TrxReportParser.ParseDiscoveryFile` strips parameter display suffixes from TRX `testName` values to compute per-method row multiplicities.
4. `StrykerReportParser.ReconcileDiscovery` verifies that total test counts (TRX vs Stryker console vs Stryker JSON) AND per-method row multiplicities match exactly across all facts and `[Theory]` rows. Any mismatch marks the check `INCOMPLETE`.

## Compile-error separation and console-vs-JSON discrepancy

Stryker.NET `5.2.0` compiles mutations across `Aion.csproj` before applying `--mutate` filtering, producing project-wide `CompileError` mutants outside the selected spans (for example Safe Mode exclusions in `SeriesCalendar.cs`), and its console summary reports a higher `CompileError` count than the JSON report (`89` console vs `30` JSON on `Aion.csproj`).

`StrykerReportParser` parses both `mutation-report.json` and the captured console log to report separately:

- `compileErrorInScope`: compile errors inside selected arithmetic spans (any non-zero value marks the check `INCOMPLETE`)
- `compileErrorProjectWideJson`: project-wide `CompileError` mutants outside selected spans in `mutation-report.json`
- `compileErrorProjectWideConsole`: total `CompileError` count printed to Stryker's console summary
- `consoleVsJsonCompileErrorDiscrepancy`: `|console - json|` recorded explicitly in both console and JSON reports

## Outcome classification

| Condition | Outcome |
| --- | --- |
| No generic arithmetic files or wrappers in scope | `NOT RUN` |
| Pinned `dotnet-stryker` `5.2.0` tool not restored or unavailable | `BLOCKED` |
| Invocation timeout (> 180 s), missing `mutation-report.json`, discovery mismatch, `compileErrorInScope > 0`, missed expected scalar/vector operator, timed-out mutant, or 0 in-scope mutants | `INCOMPLETE` |
| One or more surviving or uncovered in-scope arithmetic mutants | `REVIEW` (advisory; exit code `0`) |
| All expected scalar and vector in-scope arithmetic mutations killed and discovery reconciled | `PASS` |

## Observed live verification results

Verified locally on .NET `10.0.405` (Windows x64) with Stryker.NET `5.2.0`:

1. **Direct `AddOperator<T>` scope** (`Aion.Verify standard --target src/Aion/Internal/Operations/NumericSpanOperations.cs:AddOperator`):
   - Dynamic span: `Internal/Operations/NumericSpanOperations.cs{468..594}` (lines 16–17)
   - Scalar (`left + right` -> `left - right`, line 16) and vector (`Vector<T> left + right` -> `left - right`, line 17): **2 killed, 0 survived, 0 uncovered, 0 missed operators**
   - Discovery: **1,105 / 1,105 tests reconciled** (49 `[Theory]` methods, 0 mismatches)
   - Compile errors: `in-scope=0`, `project-wide(json)=30`, `project-wide(console)=89`, `discrepancy=59`
   - Outcome: `PASS` (~36.6 s including clean Release TRX baseline)
2. **Wrapper resolution across all 4 operators** (`Aion.Verify standard --target src/Aion/TimeSeriesMath.cs`):
   - Resolved wrapper: `src/Aion/TimeSeriesMath.cs -> Internal/Operations/NumericSpanOperations.cs`
   - Dynamic spans: `AddOperator<T>{468..594}`, `SubtractOperator<T>{744..870}`, `MultiplyOperator<T>{1020..1146}`, `DivideOperator<T>{1294..1420}`
   - Scalar & vector mutations: **8 killed, 0 survived, 0 uncovered, 0 missed operators**
   - Discovery: **1,105 / 1,105 tests reconciled** (49 `[Theory]` methods, 0 mismatches)
   - Outcome: `PASS` (~38.5 s)
3. **Fault-injection check**:
   - Temporarily mutating vector `AddOperator<T>.Apply(Vector<T>, Vector<T>)` from `left + right` to `left - right` failed `Aion.Verify focused --project tests/Aion.Test/Aion.Test.csproj --filter FullyQualifiedName~TimeSeriesMathTest` (`IrregularAlignedAddition_ShouldIncludeTheTailAndOwnItsKeys`: 13 passed, 1 failed).
   - Restoring `src/` cleanly (`git checkout -- src/`) returned `TimeSeriesMathTest` to 14/14 `PASS`.

## Reproducing locally

```bash
# Restore pinned local tools (includes dotnet-stryker 5.2.0)
dotnet tool restore

# Build Aion.Verify in Release
dotnet build tools/Aion.Verify/Aion.Verify.csproj -c Release

# Advisory cross-check via delegating wrapper (all 4 generic operators)
dotnet tools/Aion.Verify/bin/Release/net10.0/Aion.Verify.dll standard \
  --target src/Aion/TimeSeriesMath.cs \
  --json artifacts/verify-stryker.json

# Narrow cross-check on a single operator struct
dotnet tools/Aion.Verify/bin/Release/net10.0/Aion.Verify.dll standard \
  --target src/Aion/Internal/Operations/NumericSpanOperations.cs:AddOperator \
  --json artifacts/verify-stryker-add.json
```
