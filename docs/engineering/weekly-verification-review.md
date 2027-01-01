# Weekly verification rotation and effectiveness review

This document specifies Aion's scheduled weekly verification rotation (`.github/workflows/weekly-verification.yml` and `Aion.Verify weekly`) and reviews the measured effectiveness of the verification system delivered across `#171`–`#179`.

All weekly mutation and expanded property runs are **advisory only**: they run on a bounded schedule on `main` (or via manual `workflow_dispatch`), never trigger on pull requests, enforce **no mutation score threshold**, and remain completely independent of `.github/workflows/ci.yml` and `.github/workflows/mutation-advisory.yml`.

## Weekly rotation schedule and slots

`.github/workflows/weekly-verification.yml` runs every Sunday at `04:00 UTC` (`cron: "0 4 * * 0"`) on `main` with strictly read-only permissions (`permissions: { contents: read }`), no repository secrets, and no shared packaging outputs (`artifacts/packages/` is untouched).

Each week, `Aion.Verify weekly` deterministically selects one of four documented Core (`src/Aion/`) slices using `(ISOWeek - 1) % 4`:

| Slot index | Slot name | Core targets (`src/Aion/`) | Tools run | Focus |
| ---: | --- | --- | --- | --- |
| `0` | `storage-window` | `Internal/Storage/SlotWindow.cs`, `Internal/Storage/AdaptiveWindow.cs`, `Internal/Storage/AdaptiveBlock.cs` | Clean Release TRX baseline + expanded FsCheck + Mutato `0.9.15` | Regular storage windows, 64-slot presence bitsets, and adaptive block compaction |
| `1` | `storage-arithmetic` | `Internal/Storage/AdaptiveWindow.Operations.cs`, `Internal/Operations/NumericSpanOperations.cs`, `Internal/Operations/SortedArrayMath.cs`, `TimeSeriesMath.cs` | Clean Release TRX baseline + expanded FsCheck + Mutato `0.9.15` + Stryker.NET `5.2.0` | Cross-profile storage arithmetic, generic `INumber<T>` scalar/vector operators, and sorted-array math |
| `2` | `aggregation-geometry` | `PeriodGeometry.cs`, `AggregationPlan.cs`, `Aggregators.cs`, `TimeSeriesAggregation.cs` | Clean Release TRX baseline + expanded FsCheck + Mutato `0.9.15` | Canonical UTC period geometry, zoned aggregation plans, and roll-up aggregators |
| `3` | `series-generation` | `TimeSeries.cs`, `Internal/Generation/GenerationComposition.cs`, `Internal/Generation/GenerationGrid.cs`, `Internal/Generation/GeneratorStrategies.cs` | Clean Release TRX baseline + expanded FsCheck + Mutato `0.9.15` | Public `TimeSeries<T>` facade and deterministic synthetic time-series generation strategies |

### Runtime and isolation guardrails

- **Job timeout:** `timeout-minutes: 20` on `ubuntu-latest`, with `timeout-minutes: 15` and `continue-on-error: true` on the execution step so `$GITHUB_STEP_SUMMARY` publishing and `actions/upload-artifact@v4` (`if: always()`, 30-day retention) always run even if a tool times out.
- **Per-tool ceilings:** default `--mutation-timeout 180` seconds per FsCheck, Mutato, and Stryker.NET invocation; mutation workers capped at `<= 2`.
- **Workspace isolation:** baseline builds, expanded FsCheck runs, Mutato runs, and Stryker.NET runs execute inside disposable staged directories outside `src/` and `tests/`, leaving the checked-out working tree clean.
- **Bounded FsCheck budget:** weekly mode defaults to `--fscheck-samples 500` (`4,500` profile-pair replays across the 9 profile pairs in `StorageHistoryPropertyTest`), bounded to `1..10000`.

## Manual trials and replay instructions

### Running a manual weekly trial locally

Build `Aion.Verify` and restore local tools first:

```bash
dotnet tool restore
dotnet build tools/Aion.Verify/Aion.Verify.csproj -c Release
```

Run the automatic ISO-week slot:

```bash
dotnet tools/Aion.Verify/bin/Release/net10.0/Aion.Verify.dll weekly \
  --mutation-output artifacts/weekly-verification \
  --json artifacts/weekly-verification/verify-report.json \
  --summary artifacts/weekly-verification/summary.md
```

Run a specific slot with explicit FsCheck sample budget and seed:

```bash
dotnet tools/Aion.Verify/bin/Release/net10.0/Aion.Verify.dll weekly \
  --rotation-slot storage-arithmetic \
  --fscheck-samples 500 \
  --fscheck-seed "7790963073781615294,3431239365702340051" \
  --mutation-timeout 180 \
  --mutation-output artifacts/weekly-verification \
  --json artifacts/weekly-verification/verify-report.json \
  --summary artifacts/weekly-verification/summary.md
```

> **Windows host note:** Windows installations without historical IANA rules for `Pacific/Apia` and `America/Sao_Paulo` fail two `CalendarContractTest` cases. For local Windows trials, append `--known-failure CalendarContractTest` so `Aion.Verify weekly` records those two known failures transparently while continuing with expanded FsCheck and mutation checks. On GitHub Actions (`ubuntu-latest`), full IANA tzdata is present and `--known-failure` is not needed.

### Triggering a manual CI trial (`workflow_dispatch`)

In GitHub Actions, open **Weekly Verification** and run **Run workflow** with optional inputs:

- `rotation_slot`: leave blank for automatic ISO-week selection, or pass `0`–`3` / slot name (`storage-window`, `storage-arithmetic`, `aggregation-geometry`, `series-generation`).
- `fscheck_samples`: bounded integer `1..10000` (default `500`).
- `fscheck_seed`: leave blank to generate and record a fresh SplitMix64 seed, or pass `<seed>,<gamma>` / `<seed>,<gamma>,<size>` to replay a prior run.
- `mutation_timeout_seconds`: per-invocation timeout ceiling in seconds (default `180`).

### Replaying expanded FsCheck runs and minimized failures

Because `StorageHistoryPropertyTest` uses `WithQuietOnSuccess(true)`, passing runs do not print their internal seed on stdout. `Aion.Verify weekly` therefore resolves or generates an explicit `<seed>,<gamma>` pair before running `dotnet test` and passes `-e AION_FSCHECK_MAX_TEST=<N> -e AION_FSCHECK_REPLAY=<seed>,<gamma>`, guaranteeing seed preservation in console, JSON (`checks[].propertyCheck`), and Markdown summary (`## Property Testing (FsCheck)`) reports for both passing and failing runs.

To replay a recorded run directly with VSTest:

```bash
AION_FSCHECK_MAX_TEST=500 \
AION_FSCHECK_REPLAY="<seed>,<gamma>" \
dotnet test tests/Aion.Test/Aion.Test.csproj -c Release \
  --filter "FullyQualifiedName~StorageHistoryPropertyTest"
```

When a property falsifies, `Aion.Verify weekly` extracts the reported run seed, failing-step seed (`<seed>,<gamma>,<size>`), test/shrink counts, and minimized counterexample from TRX/stdout and prints both the full-run replay command and the single-step minimal replay command (`AION_FSCHECK_MAX_TEST=1 AION_FSCHECK_REPLAY="<stepSeed>,<stepGamma>,<size>"`).

## Separating tool failures from behavioral regressions

Weekly reports explicitly partition unresolved checks so that tool timeouts, missing local tools, or reporting glitches are never mistaken for behavioral regressions:

| Outcome | Meaning | Examples | Action |
| --- | --- | --- | --- |
| `FAIL` | **Confirmed behavioral or build regression** | Isolated Release build failure, unexpected `Aion.Test` failure, or FsCheck property falsification | Reproduce immediately using the recorded command/seed/counterexample and fix the regression |
| `REVIEW` | **Advisory mutation findings** (no score threshold) | Mutato or Stryker.NET survivors or uncovered sites | Triage whether each survivor is a real test gap (add targeted test/property) or an equivalent optimization (document/ignore) |
| `INCOMPLETE` | **Tool or execution failure** — not a confirmed regression | Per-invocation timeout, missing/corrupt TRX or JSON report, 0 discovered tests, discovery mismatch, invalid slot | Inspect retained logs/TRX/partial artifacts; narrow scope or adjust timeout/tooling rather than treating as a product bug |
| `BLOCKED` | **Missing prerequisite** | `mutato` or `dotnet-stryker` not restored | Run `dotnet tool restore` |
| `NOT RUN` | **Intentionally out of scope** | `mutation:stryker` on non-arithmetic rotation slots (`storage-window`, `aggregation-geometry`, `series-generation`) | No action needed |

## Observed measurements and effectiveness review (`#171`–`#179`)

### Local trial measurements across all four weekly rotation slots

All five trials below were executed locally on `.NET 10.0.405` (Windows 10 X64, `--fscheck-samples 500`, `--known-failure CalendarContractTest` for the two Windows IANA omissions):

| Trial / Slot | Total elapsed | Expanded FsCheck (500 pairs) | Mutato `0.9.15` | Stryker.NET `5.2.0` | Discovery parity | Retained artifacts verified |
| --- | ---: | --- | --- | --- | --- | --- |
| `storage-window` (complete) | `48.489s` | `PASS` `3.099s` (`22/22`, seed `10602913875587977380,6353880331422252063`) | `REVIEW` `40.064s` (`691` killed, `114` survived, `8` uncovered, `2` ignored, `0` crash/timeout) | `NOT RUN` | Mutato `1096/1096` matched | Baseline build/test logs + TRX, FsCheck TRX/log, Mutato JSON/HTML/logs, `verify-report.json`, `summary.md` |
| `storage-arithmetic` (complete) | `59.862s` | `PASS` `3.045s` (`22/22`, seed `7790963073781615294,3431239365702340051`) | `REVIEW` `15.742s` (`266` killed, `26` survived, `9` uncovered, `0` crash/timeout; missing `AddOperator<T>` `+`) | `PASS` `35.013s` (`8/8` killed, `0` in-scope compile errors; project-wide JSON `30` vs console `89`, discrepancy `59`) | Mutato `1096/1096`, Stryker `1106/1106` (`49` `[Theory]` methods) | Baseline logs/TRX, FsCheck TRX/log, Mutato JSON/HTML/logs, Stryker JSON/HTML/log/TRX, `verify-report.json`, `summary.md` |
| `aggregation-geometry` (complete) | `21.631s` | `PASS` `2.938s` (`22/22`, seed `7583068397922407651,6102332133497243129`) | `REVIEW` `13.399s` (`150` killed, `21` survived, `2` uncovered, `0` crash/timeout) | `NOT RUN` | Mutato `1096/1096` matched | Baseline logs/TRX, FsCheck TRX/log, Mutato JSON/HTML/logs, `verify-report.json`, `summary.md` |
| `series-generation` (complete) | `28.487s` | `PASS` `3.149s` (`22/22`, seed `7529021362523541886,16293720287787187495`) | `REVIEW` `19.976s` (`460` killed, `57` survived, `11` uncovered, `0` crash/timeout) | `NOT RUN` | Mutato `1096/1096` matched | Baseline logs/TRX, FsCheck TRX/log, Mutato JSON/HTML/logs, `verify-report.json`, `summary.md` |
| `storage-window` (controlled incomplete, `--mutation-timeout 1`) | `7.698s` | `INCOMPLETE` `1.063s` (timed out at `1s`; seed `6238306386024894110,12153726449900269987` + replay commands preserved) | `INCOMPLETE` `1.322s` (timed out at `1s`; `stdout`/`stderr` logs retained) | `NOT RUN` | Baseline TRX `1106` captured | `summary.md` separated `Tool / execution issues (INCOMPLETE / BLOCKED)` from `Behavioral regressions (FAIL)`; `verify-report.json`, logs, and baseline TRX retained |

### Cross-ticket effectiveness findings (`#169`, `#171`–`#179`)

| Dimension | Measured evidence | Assessment |
| --- | --- | --- |
| **Confirmed defects & test gaps caught** | Pilot mutation (`#169`) and `StorageHistoryPropertyTest` (`#175`) caught the real 64-slot word-boundary defect in `SlotWindow.cs:118` (`>=` -> `>`) that had escaped all `1,083` existing tests. Controlled fault injection confirmed FsCheck falsified `SlotWindow.cs:118` in `2` tests (`5` shrinks -> `Left=[]; Right=[remove(0)]`) and `AdaptiveWindow.Operations.cs:49` in `1` test (`12` shrinks -> `Left=[set(0)=0]; Right=[set(1)=0]`). Weekly rotation trials additionally exposed concrete uncovered/surviving paths in `AggregationPlan.cs` (lines `32,36,37,48,55,64,65,81`), `AdaptiveBlock.cs` (lines `40,56,60,308,309`), `SortedArrayMath.cs` (lines `65,103,128`), and `GenerationGrid.cs` (uncovered `Validate()` guards at lines `58,70`). | **High value when scoped.** Property tests and targeted mutation find boundary and state-machine bugs that example-based tests miss. |
| **Runtime & resource cost** | Local FsCheck: `~0.55s` warm median at `100` pairs (`standard` / CI), `~3.0s` at `500` pairs (`weekly`). Focused PR Mutato (`SlotWindow.cs:115-129`): `16.4s–17.0s`. Focused PR Mutato + Stryker (`NumericSpanOperations.cs:14-19`): `52.6s`. Full weekly slots: `21.6s–59.9s` locally (`<= 2` workers, zero OOM/crash-only verdicts). | **Well within budget** (`10 min` PR cap, `20 min` weekly cap). |
| **Missed operators & wrapper blindness** | Mutato `0.9.15` silently skips generic `INumber<T>` scalar/vector `+` operators (`NumericSpanOperations.cs:16-17` `AddOperator<T>`). Neither Mutato nor Stryker mutates delegating wrappers (`TimeSeriesMath.cs`, `TimeSeriesAggregation.cs`, `TimeSeries.cs` operator overloads) without explicit target expansion. | **Mitigated by dual-tool routing & wrapper expansion**, but requires maintaining wrapper mappings when new internal kernels are added. |
| **Unstable verdicts & tool discrepancies** | Stryker.NET `5.2.0` reports a persistent project-wide compile-error discrepancy (`89` console vs `30` JSON, `discrepancy=59`, `in-scope=0`) on every run. Mutato flags equivalent performance-guard mutations (e.g., `NumericSpanOperations.cs:18,25,32` `CanVectorize => true -> false` where scalar fallback computes identical values) as `Survived`. | **Requires human triage.** Confirms why raw mutation score percentages are unsuitable as CI gates. |
| **Estimated human review effort** | Focused PR slices (`1–5` survivors): `~5–10 min`. Weekly `aggregation-geometry` (`21` survivors, `2` uncovered) and `storage-arithmetic` (`26` survivors, `9` uncovered, ~`9` equivalent SIMD flags): `~15–30 min`. Broad `storage-window` (`114` survivors, `8` uncovered) and `series-generation` (`57` survivors, `11` uncovered): `~30–60 min` if reviewed in full; best triaged incrementally by inspecting uncovered lines and high-risk guards first. | **Manageable for weekly cadence** when triaged as an engineering backlog rather than a blocking PR checklist. |
| **Longitudinal GitHub Actions history** | **Not yet available.** `.github/workflows/weekly-verification.yml` is newly introduced in `#179`, so multi-week `ubuntu-latest` wall-clock variance, runner timeout rates, and survivor burn-down trends have not yet been observed on `main`. | **Re-measure after 4–8 scheduled weekly runs on `main`.** |

## Prioritized next verification investments

### Property-testing priorities (ranked by observed evidence)

| Priority | Area | Concrete evidence from `#171`–`#179` | Recommended property suite |
| ---: | --- | --- | --- |
| **1** | **Aggregation** (`AggregationPlan.cs`, `PeriodGeometry.cs`, `Aggregators.cs`) | Weekly `aggregation-geometry` trial exposed `21` survivors and `2` uncovered sites, including boundary comparisons and guard removals in `AggregationPlan.cs` (`32,36,37,48,55,64,65,81`) and `PeriodGeometry.cs:59`. | Generate random regular/irregular series across granularities and roll-up windows; compare `Aggregate` results against a simple reference bucketing model (sum/mean/min/max/first/last/count, empty buckets, and gap handling). |
| **2** | **Segment writes & compaction** (`AdaptiveBlock.cs`, `AdaptiveWindow.cs`, `SlotWindow.cs`) | `storage-window` trial exposed `114` survivors and `8` uncovered sites including `AdaptiveBlock.cs:40,56,60,308,309` fill/compaction paths; `StorageHistoryPropertyTest` currently focuses on point assignments/removals rather than full segment-write + compaction histories. | Extend `StorageHistoryPropertyTest` with arbitrary half-open segment writes (`SetSegment`), overlapping overwrites, partial removals, and explicit uniform/dictionary block compaction checks across all 9 profile pairs and 64-slot / block boundaries. |
| **3** | **Calendars & DST transitions** (`Calendar`, zoned aggregation) | Half-day+ roll-ups resolve local boundaries through `AggregationPlan`; skipped and ambiguous local clocks (spring-forward / fall-back, historical IANA zone shifts) are easy to mis-handle with hand-picked examples. | Generate timestamps around real IANA DST transition years (spring-forward 23h days, fall-back 25h days, leap days, ISO Monday week boundaries) and verify monotonic UTC bucket starts, disjoint half-open coverage, and exact local-clock reconstruction. |
| **4** | **Timestamp parity (ADR 0006)** (`Aion` vs `Aion.NodaTime`) | `PublicApiParityTest` checks public API surface reflection, and linked contract tests cover curated scenarios, but generated histories currently run only against `Aion.Test`. | Replay generated storage, arithmetic, and aggregation histories identically on `TimeSeries<T>` and `NodaTimeSeries<T>` (and verify matching assertion failures on `Aion.Assertions` vs `Aion.NodaTime.Assertions`). |
| **5** | **Generators** (`GenerationComposition.cs`, `GenerationGrid.cs`, `GeneratorStrategies.cs`) | `series-generation` trial surfaced `57` survivors and `11` uncovered sites, including boundary comparisons in `GenerationComposition.cs` (`12,20,31,36,48`) and uncovered `Validate()` calls in `GenerationGrid.cs:58,70`. | Property-test deterministic seed reproducibility, grid alignment & exact slot count, bounds/value invariants for each strategy, and native-vs-NodaTime generator parity. |
| **6** | **Formulas** (`Aion.Formulas`) | Currently outside Core `src/Aion/` mutation rotation (`Aion.Formulas` has unit tests only). | Property-test expression parser/formatter round-tripping, operator precedence, algebraic identities (`a + 0 == a`, `a - a == 0` where defined), sparse/stepwise alignment, and invalid-formula diagnostics. |

### Mathematical risks warranting Lean models

Lean proofs (`verification/Aion/`) pay off where subtle edge cases combine infinite or combinatorial state spaces with crisp algebraic specifications — not for thin C# glue. Based on the `#171`–`#179` evidence, three areas warrant Lean models and checked-in reference vectors (`verification/vectors/`):

1. **Zoned / DST calendar-period aggregation partitioning:** Formalize local-to-UTC bucket boundary resolution for half-day+ granularities across spring-forward (23h) and fall-back (25h) transitions, proving partition completeness, non-overlap, and exact UTC start retention in `AggregationPlan`.
2. **Multi-block `AdaptiveBlock` compaction & uniform/dictionary encoding semantics:** Formalize the state transitions between dense, uniform-value, and sparse/compressed adaptive blocks under arbitrary point writes, segment fills, and removals, proving observational equivalence to an abstract `int -> Option T` map across `Performance`, `Balanced`, and `MemoryEfficient` profiles.
3. **Formula evaluation & observation-alignment semantics (`Aion.Formulas`):** Formalize sparse vs stepwise alignment and missing-observation propagation for binary and unary formula expressions, generating cross-checked vectors for `Aion.Formulas.Test`.

## Criteria for revisiting gating (without a mutation score threshold)

Aion **does not and will not impose a numeric mutation score threshold** (such as "mutation score >= 80%") as a PR or release gate. Equivalent optimization survivors (e.g., SIMD `CanVectorize` fallbacks), tool-specific operator blind spots (Mutato skipping generic `+`), and Stryker.NET's project-wide compile-error reporting discrepancy make percentage thresholds noisy and counterproductive.

Before promoting **any** check from the advisory weekly/PR pipeline into `.github/workflows/ci.yml` as a merge-gating check, all of the following evidence criteria must be met:

1. **Longitudinal CI stability:** At least **8 consecutive scheduled weekly runs** on `main` (`ubuntu-latest`) with `0` unexplained `INCOMPLETE` or `BLOCKED` verdicts and `100%` baseline-to-tool discovery parity.
2. **Deterministic, zero-false-positive signal:** Every failure mode of the promoted check must correspond strictly to a confirmed behavioral regression (`FAIL`), never to equivalent-mutant noise or tool discrepancies.
3. **Bounded PR latency:** Adding the check to PR CI must stay comfortably within the existing CI budget (`<= 2 minutes` p95 incremental wall-clock cost on `ubuntu-latest`).
4. **Right mechanism for gating:** Prefer promoting **fast FsCheck property suites** (which already run in `< 1s` at `100` pairs in `Aion.Test`) and **Lean vector checks** as gating checks, while keeping mutation testing (`Mutato` + `Stryker.NET`) advisory as a diagnostic tool that reveals where new property tests or unit tests are needed.
5. **Explicit maintainer decision:** Any promotion from advisory to gating must be reviewed and recorded as a dedicated ADR rather than enabled silently by editing a workflow threshold.
