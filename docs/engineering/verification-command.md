# Verification command (`Aion.Verify`)

`Aion.Verify` is a cross-platform .NET 10 console application in `tools/Aion.Verify` that wraps Aion's Release build and test commands with consistent guardrails and structured reporting. It is kept outside `src/`, `tests/`, and `Aion.slnx` so it introduces no production library references or NuGet packaging changes.

## Available modes

| Mode | Status | Purpose |
| --- | --- | --- |
| `focused` | **Available** | Fresh incremental Release build and explicitly filtered VSTest run for one test project. Works offline after restore without Python or PostgreSQL. |
| `standard` | **Available** | Diff-aware verification from a verified Git merge base plus committed, staged, unstaged, and untracked changes. Selects affected suites, dependent packages, ADR 0006 timestamp/assertion parity, docs, Lean, CI, or packaging checks with explicit reasons, and emits matching console and JSON reports. |
| `full` | **Available** | Reproduce all CI merge checks (configuration, Lean, Release build, packaging, isolated consumers, all solution test suites, PostgreSQL example, docs) independently of the git diff. Reports missing prerequisites and pre-existing failures explicitly without treating partial evidence as a pass. |
| `mutation` | **Available** | Standalone read-only advisory mutation pipeline (verified merge base, isolated clean Release TRX baseline, scoped Mutato `0.9.15` + Stryker.NET `5.2.0`, console/JSON/Markdown summary reports) used locally and by `.github/workflows/mutation-advisory.yml`. See [Advisory mutation CI](advisory-mutation-ci.md). |
| `weekly` | **Available** | Scheduled advisory weekly rotation across four documented Core slices (deterministic ISO-week mapping or `--rotation-slot`), running isolated clean Release baseline TRX, expanded bounded FsCheck property samples with preserved seed and replay commands, and isolated Mutato `0.9.15` (+ Stryker.NET `5.2.0` on `storage-arithmetic`). Used locally and by `.github/workflows/weekly-verification.yml`. See [Weekly verification review](weekly-verification-review.md). |
| `mutation:mutato` | **Available** | Isolated repository-local Mutato `0.9.15` cross-check on changed or `--target` Core behavior (`src/Aion/`), integrated into `standard`, `mutation`, `weekly`, and advisory `full` modes. See [Mutato verification](mutato-verification.md). |
| `mutation:stryker` | **Available** | Isolated advisory Stryker.NET `5.2.0` generic arithmetic cross-check (`src/Aion/Internal/Operations/NumericSpanOperations.cs` and delegating wrappers), integrated into `standard`, `mutation`, `weekly`, and advisory `full` modes. See [Stryker.NET arithmetic cross-check](stryker-arithmetic-verification.md). |

Existing CI checks (`.github/workflows/ci.yml`, `.github/workflows/docs.yml`, `scripts/check_ci.py`, `scripts/docs.py`, and `scripts/verify-packages.sh`) remain **unconditional and authoritative** for every PR scenario. Local `Aion.Verify` runs complement CI and clarify what still depends on CI; they never replace or conditionally skip CI jobs.

## Setup

Prerequisites: [.NET 10 SDK](https://dotnet.microsoft.com/download) (matching `global.json`) and Git. Focused library runs do not require Python, Lean, Docker, or PostgreSQL.

Run one-time restore and build setup while online (or with a populated local NuGet cache):

```bash
dotnet restore Aion.slnx
dotnet build tools/Aion.Verify/Aion.Verify.csproj -c Release
```

After setup, focused library verification runs offline by default because `Aion.Verify` passes `--no-restore` to `dotnet build`. Pass `--restore` if you changed a `.csproj` or `Directory.Packages.props`.

## Example invocations

### Named behavior test

Using the prebuilt runner (lowest overhead, ~0.25 s runner overhead):

```bash
dotnet tools/Aion.Verify/bin/Release/net10.0/Aion.Verify.dll focused \
  --project tests/Aion.Test/Aion.Test.csproj \
  --filter FullyQualifiedName~ShiftedWindows_ShouldMatchExplicitPointsAcrossWordBoundaries
```

Or via `dotnet run` (automatically rebuilds `Aion.Verify` if edited, adding ~1.5 s of MSBuild up-to-date check overhead):

```bash
dotnet run --project tools/Aion.Verify -c Release -- focused \
  --project tests/Aion.Test/Aion.Test.csproj \
  --filter FullyQualifiedName~ShiftedWindows_ShouldMatchExplicitPointsAcrossWordBoundaries
```

### Lean reference comparison

```bash
dotnet tools/Aion.Verify/bin/Release/net10.0/Aion.Verify.dll focused \
  --project tests/Aion.Test/Aion.Test.csproj \
  --filter FullyQualifiedName~LeanReferenceTest
```

Passing `LeanReferenceTest` samples agreement between the compiled C# implementation and the checked-in Lean vectors (`verification/vectors/*.json`). It does not re-check Lean proofs or vector freshness (`lake build` and `lake exe vectors --check` require the Lean toolchain; see [Verification](index.md)).

### CLI options (`focused`)

| Option | Required | Description |
| --- | --- | --- |
| `--project <path>` | Yes | Target test `.csproj` path (relative to repository root or absolute). |
| `--filter <expr>` | Yes | Non-empty VSTest filter expression. |
| `--repo <path>` | No | Repository root (defaults to discovering `Aion.slnx` or `.git` upward). |
| `--restore` | No | Allow NuGet restore during the target build (default is `--no-restore`). |
| `--no-restore` | No | Explicitly disable NuGet restore during build (default). |
| `--json <path\|->` | No | Write a machine-readable JSON report to `<path>` (alongside console output) or `-` (stdout). |
| `--format <console\|json>` | No | Select stdout report format (`console` default, or `json`). |
| `-h`, `--help` | No | Print usage and available modes. |

## Standard verification (`standard` mode)

`standard` mode selects checks from a verified Git merge base (`--base <ref>`, or auto-detected `origin/main` then `main`) across **committed** (`<merge-base>..HEAD`), **staged**, **unstaged**, and **untracked** files. Every selected check records its exact trigger(s) and selection reason in both console and JSON reports.

### Exact `standard` mode invocations

Using the prebuilt runner:

```bash
dotnet tools/Aion.Verify/bin/Release/net10.0/Aion.Verify.dll standard
```

With an explicit merge base and a matching JSON report file alongside console output:

```bash
dotnet tools/Aion.Verify/bin/Release/net10.0/Aion.Verify.dll standard \
  --base origin/main \
  --json artifacts/verify-report.json
```

For test-only edits (point `--target` at the production file(s) under test so dependent checks and mutation targets are selected):

```bash
dotnet tools/Aion.Verify/bin/Release/net10.0/Aion.Verify.dll standard \
  --target src/Aion/TimeSeriesMath.cs \
  --target src/Aion/Internal/Storage/SlotWindow.cs
```

Emit JSON directly to stdout (`--format json` or `--json -`):

```bash
dotnet tools/Aion.Verify/bin/Release/net10.0/Aion.Verify.dll standard --format json
```

### CLI options (`standard`)

| Option | Required | Description |
| --- | --- | --- |
| `--base <ref>` | No | Explicit Git base ref used to compute `<merge-base>..HEAD` (defaults to `origin/main`, then `main`). If the merge base cannot be verified, `standard` exits `1` with `Overall: INCOMPLETE`. |
| `--target <path[:start[-end]\|:Symbol]>` | No | Repeatable. Explicit production file, directory, line-range, or `:Symbol` target for test-only edits or scoped Core Mutato and Stryker.NET verification. |
| `--mutation-output <dir>` | No | Directory to retain isolated Mutato and Stryker.NET logs, JSON, and HTML reports (defaults to `artifacts/verify-mutation/<run-id>`). |
| `--mutation-timeout <seconds>` | No | Per-invocation Mutato / Stryker.NET timeout in seconds (default `180`, positive integer). |
| `--repo <path>` | No | Repository root (defaults to discovering `Aion.slnx` or `.git` upward). |
| `--restore` / `--no-restore` | No | Control solution NuGet restore before Release build (`--restore` is default in `standard` mode). |
| `--verify-doc-packages` | No | Pass `--verify-packages` to `python scripts/docs.py` when docs checks are selected. |
| `--known-failure <name>` | No | Repeatable. Separates matching known pre-existing failures under `Known fail:` while keeping the check and overall outcome `FAIL` (exit `1`). |
| `--json <path\|->` | No | Write a matching JSON report to `<path>` alongside console output, or `-` for stdout. |
| `--format <console\|json>` | No | Select stdout report format (`console` default, or `json`). |
| `-h`, `--help` | No | Print usage and available modes. |

### Selection rules

| Changed or targeted path | Selected checks |
| --- | --- |
| `src/Aion/` | Solution Release build, `Aion.Test` (including FsCheck storage properties and `LeanReferenceTest`), all dependent suites (`Aion.NodaTime.Test`, `Aion.Assertions.Test`, `Aion.NodaTime.Assertions.Test` including ADR 0006 `PublicApiParityTest`, `Aion.Formulas.Test`, `Aion.EntityFrameworkCore.PostgreSQL.Test`), plus `pack` and `package-consumers` for public (non-`Internal/`) changes. |
| `src/Aion.NodaTime/` | Solution Release build, `Aion.NodaTime.Test`, `Aion.Test`, `Aion.Assertions.Test`, `Aion.NodaTime.Assertions.Test` (ADR 0006 parity), `Aion.EntityFrameworkCore.PostgreSQL.Test`, plus `pack` and `package-consumers` for public changes. |
| `src/Aion.Assertions/` or `src/Aion.NodaTime.Assertions/` | Solution Release build, both assertion suites (`Aion.Assertions.Test` and `Aion.NodaTime.Assertions.Test` with ADR 0006 `PublicApiParityTest`), `Aion.Test`, `Aion.NodaTime.Test`, plus `pack` and `package-consumers` for public changes. |
| `tests/Shared/` | Shared behavioral and assertion contract suites across both native and NodaTime APIs (`Aion.Test`, `Aion.NodaTime.Test`, `Aion.Assertions.Test`, `Aion.NodaTime.Assertions.Test`). |
| `src/Aion.Formulas/` | Solution Release build, `Aion.Formulas.Test`, `Aion.EntityFrameworkCore.PostgreSQL.Test`, plus `pack` and `package-consumers` for public changes. |
| `src/Aion.EntityFrameworkCore.PostgreSQL/` or `examples/PostgreSQL/` | Solution Release build, `Aion.EntityFrameworkCore.PostgreSQL.Test`, `postgres-example` (`BLOCKED` cleanly when `AION_TEST_POSTGRES` / `AION_POSTGRES` is unset), plus packaging for public library changes. |
| `verification/` | `lean-build`, `lean-vectors`, solution Release build, and filtered `Aion.Test` (`FullyQualifiedName~LeanReferenceTest`). |
| `docs/` or `src/*/README.md` | `docs-tool-restore` and `docs` (`python scripts/docs.py`). |
| `.github/workflows/`, `scripts/check_ci.py`, `Aion.slnx`, `release-please*` | `configuration` (`python scripts/check_ci.py`); `Aion.slnx` also broadens solution build and test suites. |
| `scripts/verify-packages.sh`, `examples/PackageContracts/`, `Directory.Build.props`, `Directory.Packages.props`, `src/*/*.csproj` | Solution restore/build, `pack`, `package-consumers`, and broadened solution suites (`.csproj` also runs `configuration`). |
| `tools/Aion.Verify/` or `tools/Aion.Verify.Test/` | `test:Aion.Verify.Test` (built fresh outside `Aion.slnx`). |
| Ambiguous / unmapped repository files | Broadens safely to `configuration`, solution Release build, and all solution test suites (`broadened: true`), recording `unmappedFiles` explicitly. |
| Empty diff (no changed files and no `--target`) or unverified merge base | Emits `[INCOMPLETE] selection` and exits `1` — never silently passes. |

Scoped mutation checks are wired through `IMutationCheckProvider`: `mutation:mutato` runs isolated Mutato `0.9.15` checks on changed or `--target` Core behavior (`src/Aion/`, following delegating wrappers and verifying discovery against clean Release VSTest TRX; see [Mutato verification](mutato-verification.md)), and `mutation:stryker` runs an isolated advisory Stryker.NET `5.2.0` generic arithmetic cross-check with dynamic span resolution, theory-row discovery reconciliation, and compile-error reporting when generic arithmetic operators or their delegating wrappers change or in `full` mode (see [Stryker.NET arithmetic cross-check](stryker-arithmetic-verification.md)).

### Machine-readable JSON report (`--json` / `--format json`)

Console and JSON reports are rendered from the exact same `VerificationReport` model so revision, merge base, working tree status, selected scope and reasons, commands, durations, aggregate test counts (including `knownFailures`), per-check outcomes, overall verdict, and `unresolvedChecks` always agree.

Example JSON structure (`schemaVersion: 1`):

```json
{
  "schemaVersion": 1,
  "overallOutcome": "PASS",
  "exitCode": 0,
  "totalElapsedMs": 4120.5,
  "environment": {
    "revision": "<git-sha>",
    "branch": "<branch>",
    "workingChanges": { "isGitRepository": true, "isClean": false, "changedFiles": ["M src/Aion.Formulas/FormulaParser.cs"] },
    "sdkVersion": "10.0.405",
    "osDescription": "...",
    "startedAtUtc": "2027-01-01T15:30:00Z"
  },
  "selection": {
    "mode": "standard",
    "projectPath": "Aion.slnx",
    "filter": null,
    "reason": "...",
    "baseRef": "origin/main",
    "mergeBase": "<merge-base-sha>",
    "isMergeBaseVerified": true,
    "changedFiles": ["src/Aion.Formulas/FormulaParser.cs"],
    "explicitTargets": [],
    "unmappedFiles": [],
    "broadened": false,
    "selectedChecks": [
      { "checkName": "test:Aion.Formulas.Test", "reason": "Formulas evaluation and parser tests.", "triggeredBy": ["src/Aion.Formulas/FormulaParser.cs"] }
    ]
  },
  "counts": { "discovered": 101, "passed": 101, "failed": 0, "skipped": 0, "knownFailures": 0, "suiteCount": 1 },
  "outcomeCounts": { "PASS": 3, "FAIL": 0, "SKIPPED": 0, "BLOCKED": 0, "INCOMPLETE": 0, "NOT RUN": 2, "REVIEW": 0 },
  "checks": [ ... ],
  "unresolvedChecks": [
    { "name": "mutation:mutato", "outcome": "NOT RUN", "summary": "No changed Core files in src/Aion/ and no explicit --target; Mutato was not run." },
    { "name": "mutation:stryker", "outcome": "NOT RUN", "summary": "No generic arithmetic files or spans in scope; Stryker.NET was not run." }
  ]
}
```

### Agent workflow (`verify-aion` skill)

The repository-local skill in `.agents/skills/verify-aion/SKILL.md` guides coding agents through running `Aion.Verify standard` before completing implementation work, passing `--target <path>` for test-only edits, and disclosing every unresolved check (`FAIL`, `BLOCKED`, `INCOMPLETE`, `REVIEW`, `NOT RUN`).

## Full verification (`full` mode)

`full` mode reproduces Aion's complete CI merge verification (`.github/workflows/ci.yml` and `.github/workflows/docs.yml`) independently of the current git diff. Every unavailable prerequisite is reported as `BLOCKED` so contributors can see exactly what ran locally and what still depends on CI.

### Prerequisites for `full` mode

| Check(s) | Required prerequisite | Outcome when missing |
| --- | --- | --- |
| `configuration`, `docs` | Python 3.12+ with `PyYAML` (`python3` or `python` on `PATH`) | `BLOCKED` |
| `lean-build`, `lean-vectors` | Lean toolchain (`lake` on `PATH`, matching `verification/lean-toolchain`) | `BLOCKED` |
| `restore`, `build`, `pack`, `test:*`, `docs-tool-restore` | .NET 10 SDK (matching `global.json`) | Fails if unavailable |
| `package-consumers` | POSIX `bash` (Linux/macOS `bash` or Windows Git Bash on `PATH`) | `BLOCKED` (including unconfigured WSL `bash.exe` stub) |
| `test:Aion.EntityFrameworkCore.PostgreSQL.Test` | PostgreSQL 14+ server with `CREATEDB` and `AION_TEST_POSTGRES` set | `BLOCKED` (other solution tests still run) |
| `postgres-example` | PostgreSQL server and `AION_POSTGRES` set | `BLOCKED` |
| `docs` | Local Git release tag matching `Aion-v*` (for example `git fetch --tags`) and `dotnet tool restore` (`docfx`) | `BLOCKED` |

### Exact `full` mode invocations

Using the prebuilt runner:

```bash
dotnet tools/Aion.Verify/bin/Release/net10.0/Aion.Verify.dll full
```

Or via `dotnet run`:

```bash
dotnet run --project tools/Aion.Verify -c Release -- full
```

With optional documentation package verification (`python scripts/docs.py --verify-packages`) and explicit separation of known pre-existing failures:

```bash
dotnet tools/Aion.Verify/bin/Release/net10.0/Aion.Verify.dll full \
  --verify-doc-packages \
  --known-failure Aion.NodaTime.Test.TimeSeriesInteropTest.NativeViewAndSnapshotKeepOffsetsAcrossSkippedDate \
  --known-failure Aion.Contracts.CalendarContractTest.MidnightAndSkippedDates \
  --known-failure Aion.Contracts.CalendarContractTest.SparseReadersKeepExactLocalClocks
```

### CLI options (`full`)

| Option | Required | Description |
| --- | --- | --- |
| `--repo <path>` | No | Repository root (defaults to discovering `Aion.slnx` or `.git` upward). |
| `--verify-doc-packages` | No | Pass `--verify-packages` to `python scripts/docs.py`. |
| `--known-failure <name>` | No | Repeatable. Marks matching failing test names (exact or method prefix) as `Known fail:` in the report while still keeping the check and overall verdict as `FAIL` (exit `1`). |
| `--target <path[:start[-end]\|:Symbol]>` | No | Repeatable. Optional Core production target(s) for the post-ordinary advisory `mutation:mutato` and `mutation:stryker` cross-checks (diff-independent; when omitted, `mutation:mutato` reports `NOT RUN` and `mutation:stryker` evaluates all four generic arithmetic operators in `NumericSpanOperations.cs`). |
| `--mutation-output <dir>` | No | Directory to retain isolated Mutato and Stryker.NET logs, JSON, and HTML reports (defaults to `artifacts/verify-mutation/<run-id>`). |
| `--mutation-timeout <seconds>` | No | Per-invocation Mutato / Stryker.NET timeout in seconds (default `180`, positive integer). |
| `--json <path\|->` | No | Write a matching JSON report to `<path>` alongside console output, or `-` for stdout. |
| `--format <console\|json>` | No | Select stdout report format (`console` default, or `json`). |
| `-h`, `--help` | No | Print usage and available modes. |

### Checks executed in `full` mode

1. **`configuration`**: `python scripts/check_ci.py` (CI test discovery, workflow permissions, and release metadata).
2. **`lean-build` and `lean-vectors`**: `lake build` and `lake exe vectors --check` in `verification/`. If `lean-build` fails, `lean-vectors` is reported as `BLOCKED`.
3. **`restore` and `build`**: `dotnet restore Aion.slnx`, then `dotnet build Aion.slnx --no-restore -c Release -p:TreatWarningsAsErrors=true -p:WarningsNotAsErrors=CS1591`.
4. **`pack` and `package-consumers`**: `dotnet pack <src/*/*.csproj> --no-build -c Release --output artifacts/verify-packages/<run-id>` for all six library packages (temporary output removed after the run), followed by `bash scripts/verify-packages.sh` for isolated NuGet consumer contracts (`Native`, `Noda`, `Combined`, `Formulas`, `Assertions`, `PostgreSQL`). On Windows, `Aion.Verify` invokes the resolved `bash` from `PATH` and automatically retries with `-o igncr` when `scripts/verify-packages.sh` is checked out with CRLF line endings.
5. **Serial solution tests (`test:<Project>`)**: Discovers every test project in `Aion.slnx` and executes each serially (`-m:1 --no-build -c Release --logger trx ... -- RunConfiguration.TreatNoTestsAsError=true`), covering Core, assertions, generators, FsCheck property tests, formulas, NodaTime, and timestamp public API parity (`PublicApiParityTest`). `Aion.EntityFrameworkCore.PostgreSQL.Test` checks `AION_TEST_POSTGRES` up front so missing PostgreSQL is reported as `BLOCKED` without skipping non-PostgreSQL suites.
6. **`postgres-example`**: `dotnet run --project examples/PostgreSQL/PostgreSQL.csproj -c Release` when `AION_POSTGRES` is set (`BLOCKED` otherwise).
7. **`docs-tool-restore` and `docs`**: `dotnet tool restore` and `python scripts/docs.py` (with `--verify-packages` if requested).

### Guarantees in `full` mode

1. **No stale build reuse**: `--no-build` is passed to `pack` and solution tests **only** after `restore` and `build` both succeed in the current `Aion.Verify` invocation. If `restore` fails, `build`, `pack`, all solution tests, and `postgres-example` are reported as `BLOCKED`. If `build` fails, `pack`, all solution tests, and `postgres-example` are reported as `BLOCKED`.
2. **Partial evidence never yields `PASS`**: Any `FAIL`, `BLOCKED`, `INCOMPLETE`, `SKIPPED`, or `NOT RUN` check prevents an overall `PASS` and exits with code `1`. Missing prerequisites (`lake`, PostgreSQL, `PyYAML`, `bash`, release tags) always produce a non-zero exit code (`Overall: BLOCKED` when no checks failed, or `Overall: FAIL` when any check failed).
3. **Pre-existing failures stay distinct and non-passing**: Tests matched by `--known-failure` are listed under `Known fail:` and counted separately from unexpected failures (`known/pre-existing` vs `unexpected`), so regressions remain immediately visible while known failures never turn into passes.
4. **Serial solution execution and discovery safeguards**: Every solution test project runs serially (`-m:1`) with `RunConfiguration.TreatNoTestsAsError=true` and TRX verification, matching `.github/workflows/ci.yml`.

## Outcomes and exit codes

Every check is recorded with an explicit outcome:

| Outcome | Meaning |
| --- | --- |
| `PASS` | Check completed and verified all discovered cases with zero failures and zero skips. |
| `FAIL` | Build failed, test assertion failed, filter was malformed, or zero tests were discovered. |
| `SKIPPED` | Matched tests were all skipped (`0` executed); treated as incomplete evidence overall. |
| `BLOCKED` | Check could not run because a prerequisite failed (for example, `test` is `BLOCKED` when `build` fails so stale binaries are never reused). |
| `INCOMPLETE` | Partial or unverifiable evidence (for example, skipped tests or a missing/unreadable TRX report). |
| `NOT RUN` | Intentionally omitted from the selected mode's scope (for example, `unselected-checks` in `focused` mode). |
| `REVIEW` | Advisory findings that require human judgment (such as surviving or uncovered Core mutations from `mutation:mutato` or `mutation:stryker`, without a mandatory mutation score threshold). |

Exit codes:

- `0` — Overall `PASS` (or advisory `REVIEW` with no failing/blocked/incomplete checks).
- `1` — Overall `FAIL`, `BLOCKED`, or `INCOMPLETE`.
- `2` — Invalid CLI arguments, unavailable mode, or missing target `.csproj`.

## Guarantees in `focused` mode

1. **Fresh Release build on every run**: `Aion.Verify` always runs `dotnet build <project> -c Release -p:TreatWarningsAsErrors=true -p:WarningsNotAsErrors=CS1591` (with `--no-restore` by default). It never passes `--no-build` to the build step.
2. **Build output reused only within the current passing run**: `dotnet test --no-build` executes only immediately after the current run's build exits `0`. If the build fails, `test` is reported as `BLOCKED` and stale binaries are never executed.
3. **Discovery safeguard and TRX verification**: VSTest runs with `RunConfiguration.TreatNoTestsAsError=true` and writes a per-run TRX file under `TestResults/aion-verify/<run-id>/` (deleted after parsing). Zero discovered tests, malformed filters, missing TRX files, and all-skipped selections never exit `0`.
4. **Explicit scope and environment metadata**: Every report prints the Git revision, branch, working tree status, `.NET` SDK version, OS, selected project/filter, exact commands, elapsed times, test counts (`discovered`, `passed`, `failed`, `skipped`), and outcome counts.

## Reproducible timings and trade-offs

All measurements below were collected on the same machine and base revision:

- **Base revision**: `4b31af842c26618893024009b1e1ea2519cf9cac` (with `tools/Aion.Verify` on branch `spec-151-ticket-171`)
- **OS**: `Microsoft Windows 10.0.26300 (X64)`
- **.NET SDK**: `10.0.405`
- **Target project**: `tests/Aion.Test/Aion.Test.csproj` (Release, `TreatWarningsAsErrors=true`, `WarningsNotAsErrors=CS1591`, local NuGet cache populated)

### Cold restore, build, and focused test (`LeanReferenceTest`, 5 discovered cases)

Clean state removed `bin/` and `obj/` from `src/Aion`, `src/Aion.Assertions`, `tests/Aion.Test`, and `tools/Aion.Verify`.

| Workflow | Runner setup (one-time) | Target restore | Target build | Target test | End-to-end run wall | Runner overhead |
| --- | --- | --- | --- | --- | --- | --- |
| Direct `dotnet` (before) | — | 1.390 s | 2.114 s | 3.340 s | 6.844 s (incl. restore) | 0.000 s |
| `Aion.Verify` prebuilt DLL | 2.423 s (restore 1.209 s + build 1.214 s) | 1.078 s | 2.109 s | 3.462 s | 5.877 s (excl. restore) | 0.306 s |
| `Aion.Verify` via `dotnet run -c Release` | Included in run | 1.111 s | 1.712 s | 2.973 s | 7.131 s (excl. restore) | 2.446 s (2.233 s runner restore/build + 0.213 s probe/TRX) |

### Warm incremental build and focused test (3 comparable runs each, exact medians)

Source-edit warm runs updated the last-write timestamp of `src/Aion/TimeSeriesMath.cs` before each run to force MSBuild to recompile `Aion`, `Aion.Assertions`, and `Aion.Test`.

#### `LeanReferenceTest` — warm no-op incremental check (5 discovered cases)

| Invocation | Run 1 | Run 2 | Run 3 | Wall median | Build median | Test median | Separated runner overhead median |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Direct `dotnet` | 2.561 s | 2.585 s | 2.646 s | **2.585 s** | 1.020 s | 1.566 s | 0.000 s |
| Prebuilt `Aion.Verify.dll` | 2.870 s | 2.939 s | 2.851 s | **2.870 s** | 0.995 s | 1.592 s | **0.253 s** (host + probes + TRX) |
| `dotnet run -c Release --no-build` | 3.475 s | 3.565 s | 3.458 s | **3.475 s** | 0.975 s | 1.562 s | **0.938 s** (+0.685 s `dotnet run` eval) |
| `dotnet run -c Release` | 4.475 s | 4.427 s | 4.398 s | **4.427 s** | 0.996 s | 1.590 s | **1.819 s** (+1.566 s runner MSBuild check) |

#### `LeanReferenceTest` — warm source-edit incremental build + test (5 discovered cases)

| Invocation | Run 1 | Run 2 | Run 3 | Wall median | Build median | Test median | Separated runner overhead median |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Direct `dotnet` | 2.939 s | 2.923 s | 2.834 s | **2.923 s** | 1.208 s | 1.660 s | 0.000 s |
| Prebuilt `Aion.Verify.dll` | 3.207 s | 3.176 s | 3.057 s | **3.176 s** | 1.196 s | 1.689 s | **0.260 s** (host + probes + TRX) |
| `dotnet run -c Release --no-build` | 3.778 s | 3.698 s | 3.794 s | **3.778 s** | 1.174 s | 1.673 s | **0.931 s** (+0.671 s `dotnet run` eval) |
| `dotnet run -c Release` | 4.930 s | 4.568 s | 4.635 s | **4.635 s** | 1.182 s | 1.669 s | **1.788 s** (+1.528 s runner MSBuild check) |

#### `ShiftedWindows_ShouldMatchExplicitPointsAcrossWordBoundaries` — warm source-edit incremental build + test (8 discovered cases)

| Invocation | Run 1 | Run 2 | Run 3 | Wall median | Build median | Test median | Separated runner overhead median |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Direct `dotnet` | 2.826 s | 2.944 s | 2.673 s | **2.826 s** | 1.124 s | 1.632 s | 0.000 s |
| Prebuilt `Aion.Verify.dll` | 3.054 s | 3.005 s | 3.000 s | **3.005 s** | 1.153 s | 1.596 s | **0.256 s** (host + probes + TRX) |
| `dotnet run -c Release --no-build` | 3.681 s | 3.659 s | 3.756 s | **3.681 s** | 1.133 s | 1.592 s | **0.966 s** (+0.710 s `dotnet run` eval) |
| `dotnet run -c Release` | 4.581 s | 4.817 s | 6.507 s | **4.817 s** | 1.196 s | 1.869 s | **1.811 s** (+1.555 s runner MSBuild check) |

### Observed trade-offs, caching, and parallelism

- **No raw build/test speedup over direct `dotnet`**: Target incremental build (~1.0–1.2 s) and focused VSTest (~1.6–1.7 s) times are essentially identical whether invoked directly or through `Aion.Verify`. The tool trades a small fixed overhead for enforced Release warning checks, stale-binary protection, TRX discovery verification, and auditable reports.
- **Prebuilt DLL vs `dotnet run`**: Running the prebuilt `Aion.Verify.dll` adds **~0.25–0.26 s** median overhead (host launch + parallel environment probes + TRX parse). Running via `dotnet run -c Release` adds **~1.8 s** median overhead because `dotnet run` evaluates and up-to-date checks `Aion.Verify.csproj` on every invocation. Even `dotnet run --no-build` still pays ~0.7 s of MSBuild project evaluation. Prebuilding `tools/Aion.Verify` once during setup is the recommended edit-loop invocation.
- **Caching policy**: Only the freshly built target assembly from step 1 (`build`) is passed to step 2 (`test --no-build`) within the same `Aion.Verify` invocation. Build artifacts are never assumed fresh across separate runs, and a failed build always blocks test execution.
- **Parallelism policy**: Only the four read-only environment probes (`git rev-parse HEAD`, `git rev-parse --abbrev-ref HEAD`, `git status --porcelain=v1`, `dotnet --version`) execute concurrently in `EnvironmentProbe`. Target build and test stay strictly sequential to guarantee freshness and deterministic error reporting.

## Full verification baseline vs CI

The table below compares a local `Aion.Verify full` run at revision `8e83d0238e1b1355e78c2ed5a6982dd1f537f9e3` (branch `spec-151-ticket-174`, `Microsoft Windows 10.0.26300 (X64)`, `.NET SDK 10.0.405`, Python 3.12.10 + PyYAML 6.0.3, Git Bash, without Lean or PostgreSQL) against the authoritative Linux CI workflows (`.github/workflows/ci.yml` and `.github/workflows/docs.yml` on `ubuntu-latest`, anchored to the PR #170 baseline at `4b31af8` plus #173 FsCheck storage-history property tests):

| Check | Local outcome | Local time | Local counts / detail | Authoritative CI (`ubuntu-latest`) |
| --- | --- | --- | --- | --- |
| `configuration` | `PASS` | 0.112 s | `scripts/check_ci.py` passed | `PASS` (`check-configuration`) |
| `lean-build` | `BLOCKED` | 0.000 s | `lake` not installed on `PATH` | `PASS` (`lean-verification`) |
| `lean-vectors` | `BLOCKED` | 0.000 s | `lake` not installed on `PATH` | `PASS` (`lean-verification`) |
| `restore` | `PASS` | 1.134 s | `dotnet restore Aion.slnx` | `PASS` (`build-and-test`) |
| `build` | `PASS` | 1.221 s | Release build with `TreatWarningsAsErrors=true` (excl. `CS1591`) | `PASS` (`build-and-test`) |
| `pack` | `PASS` | 5.811 s | Packed all 6 `src/*/*.csproj` libraries (`--no-build`) | `PASS` (`build-and-test`) |
| `package-consumers` | `FAIL` | 23.951 s | `Native`, `Noda`, `Combined`, `Formulas` passed; `Assertions` hit Windows 260-char `MAX_PATH` (`MSB3030`) under a 101-char worktree path | `PASS` (`build-and-test`, all 6 contracts) |
| `test:Aion.Assertions.Test` | `PASS` | 1.452 s | `61` discovered, `61` passed | `PASS` (`61` tests) |
| `test:Aion.EntityFrameworkCore.PostgreSQL.Test` | `BLOCKED` | 0.000 s | `AION_TEST_POSTGRES` unset | `PASS` (`23` tests with Postgres 17 service) |
| `test:Aion.Formulas.Test` | `PASS` | 1.559 s | `101` discovered, `101` passed | `PASS` (`101` tests) |
| `test:Aion.NodaTime.Assertions.Test` | `PASS` | 1.508 s | `55` discovered, `55` passed (incl. `PublicApiParityTest`) | `PASS` (`55` tests) |
| `test:Aion.NodaTime.Test` | `FAIL` | 1.852 s | `1,152` discovered, `1,151` passed, `1` known pre-existing Windows TZ failure | `PASS` (`1,152` tests) |
| `test:Aion.Test` | `FAIL` | 2.247 s | `1,105` discovered, `1,103` passed, `2` known pre-existing Windows TZ failures | `PASS` (`1,105` tests) |
| `postgres-example` | `BLOCKED` | 0.000 s | `AION_POSTGRES` unset | `PASS` (`build-and-test` with Postgres 17 service) |
| `docs-tool-restore` | `PASS` | 0.228 s | `dotnet tool restore` (`docfx`) | `PASS` (`docs.yml`) |
| `docs` | `FAIL` | 51.598 s | API metadata, runnable examples, DocFX build (0 warnings), and link check across 285 pages ran; `TemporaryDirectory` cleanup raised `WinError 145` on Windows | `PASS` (`docs.yml`) |

**Discovery parity and baseline delta**:

- Local `Aion.Verify full` discovered all **6** solution test projects from `Aion.slnx` (matching `scripts/check_ci.py` and `ci.yml`).
- Local execution covered **2,474** tests across the 5 non-PostgreSQL suites (`2,471` passed, `3` known pre-existing Windows TZ failures, `0` skipped) plus **23** blocked PostgreSQL tests = **2,497** total solution tests, up **+22** from the PR #170 baseline (`2,475` tests at `4b31af8`) due to the #173 FsCheck storage-history property tests (`2,475 + 22 = 2,497`).
- Total local wall time was **93.036 s** with `Outcomes: PASS=8, FAIL=4, SKIPPED=0, BLOCKED=4, INCOMPLETE=0, NOT RUN=0, REVIEW=0` and **`Overall: FAIL (exit 1)`**.

**Pre-existing Windows-only failures observed without being treated as passes**:

1. `Aion.NodaTime.Test.TimeSeriesInteropTest.NativeViewAndSnapshotKeepOffsetsAcrossSkippedDate` (Windows `Pacific/Apia` 2011-12-30 offset difference vs Linux IANA TZ data).
2. `Aion.Contracts.CalendarContractTest.SparseReadersKeepExactLocalClocks` (`Pacific/Apia`, 2011-12-30).
3. `Aion.Contracts.CalendarContractTest.MidnightAndSkippedDates` (`America/Sao_Paulo`, 2018-11-04).

Passing those three names via `--known-failure` separates them under `Known fail:` (showing `1 known/pre-existing, 0 unexpected` and `2 known/pre-existing, 0 unexpected`) so any new regression is immediately visible, while still exiting `1` (`Overall: FAIL`).

**Missing-prerequisite and failed-check verification**:

- **Missing prerequisites**: Observed live for `lean-build`, `lean-vectors` (`lake`), `test:Aion.EntityFrameworkCore.PostgreSQL.Test` (`AION_TEST_POSTGRES`), and `postgres-example` (`AION_POSTGRES`), and covered deterministically in `tools/Aion.Verify.Test/FullVerificationRunnerTest.cs` for missing `lake`, missing PostgreSQL env vars, missing `PyYAML`, missing `bash`/unconfigured WSL `bash.exe`, and missing release tags.
- **Failed check propagation**: Verified both live (failed `package-consumers`, test suites, and `docs` keep overall verdict `FAIL` / exit `1`) and in `FullVerificationRunnerTest` (failed `restore` or `build` blocks `pack`, all solution tests, and `postgres-example` with zero `--no-build` reuse; failed `lean-build` blocks `lean-vectors`; skipped or zero-discovered test runs never exit `0`).

## Implemented verification capabilities

The verification pilot (#151) ships all five CLI modes (`focused`, `standard`, `full`, `mutation`, and `weekly`) and both advisory CI workflows:

1. **`focused` mode** (#171) — fast offline edit-loop verification with fresh Release build, TRX discovery verification, and structured reports.
2. **Arithmetic behavior coverage audit** (#172) — documented coverage map for arithmetic edge cases and profiles.
3. **Replayable FsCheck storage-history property tests** (#173) — independent-model verification across all nine regular storage profile pairs.
4. **`full` mode** (#174) — complete, diff-independent local CI reproduction with explicit prerequisite blocking and baseline parity.
5. **`standard` mode and agent workflow** (#175) — diff-aware scope selection from a verified merge base plus committed/staged/unstaged/untracked changes, automatic inclusion of dependent packages and ADR 0006 timestamp/assertion parity, explicit `--target` production paths for test-only edits, a repository-local `verify-aion` skill, and matching console/JSON reports.
6. **Isolated Mutato Core mutation checks** (#176) — repository-local Mutato `0.9.15` in a disposable staged workspace (max 2 workers, 180s timeout, delegating-wrapper targeting, `:Symbol` and `:start-end` targeting, clean Release TRX test identity verification, structured console/JSON metrics, and retained logs/JSON/HTML reports; see [Mutato verification](mutato-verification.md)).
7. **Scoped Stryker.NET generic arithmetic cross-check** (#177) — repository-local Stryker.NET `5.2.0` fallback for generic arithmetic operators in `NumericSpanOperations.cs` and their delegating wrappers, wired into `standard`, `mutation`, `weekly`, and `full` modes through `IMutationCheckProvider` (see [Stryker.NET arithmetic cross-check](stryker-arithmetic-verification.md)).
8. **Advisory PR mutation workflow (`mutation` mode)** (#178) — standalone read-only workflow (`.github/workflows/mutation-advisory.yml`) backed by `Aion.Verify mutation` with bounded timeouts, Markdown `$GITHUB_STEP_SUMMARY` reports, and uploaded evidence bundles (see [Advisory mutation CI](advisory-mutation-ci.md)).
9. **Scheduled weekly verification rotation (`weekly` mode)** (#179) — deterministic 4-slice weekly rotation (`.github/workflows/weekly-verification.yml`) backed by `Aion.Verify weekly` running expanded bounded FsCheck property samples with preserved replay seeds alongside isolated Mutato and Stryker.NET checks (see [Weekly verification review](weekly-verification-review.md)).

**CI authority**: Existing GitHub Actions workflows (`.github/workflows/ci.yml` and `.github/workflows/docs.yml`) remain **unconditional for every PR scenario**. `Aion.Verify` never relaxes, replaces, or conditionally skips required CI merge checks, and advisory mutation/weekly checks enforce no mandatory mutation score threshold.

## Troubleshooting

- **`error NETSDK1004: Assets file '.../obj/project.assets.json' not found`**: Run `dotnet restore Aion.slnx` (or re-run `Aion.Verify focused` once with `--restore`) before running offline focused checks.
- **`[FAIL] test` with `No tests matched the filter (0 discovered)`**: Verify the test method or class name and filter syntax (for example `FullyQualifiedName~LeanReferenceTest`). `Aion.Verify` intentionally fails empty selections via `RunConfiguration.TreatNoTestsAsError=true` and TRX verification.
- **`[FAIL] test` with `Incorrect format for TestCaseFilter`**: Fix the VSTest filter expression (balanced parentheses, valid operator `=`, `!=`, `~`, `!~`).
- **`[BLOCKED] test` after `[FAIL] build`**: Fix the compiler error or warning shown under `build` (`TreatWarningsAsErrors=true`, excluding `CS1591`). `Aion.Verify` never runs tests against previously compiled binaries.
- **`[SKIPPED] test` and `Overall: INCOMPLETE (exit 1)`**: All tests matched by your filter have `Skip = "..."`. Broaden or change `--filter` so at least one test executes.
- **`[BLOCKED] lean-build` / `lean-vectors` in `full` mode**: Install the Lean toolchain pinned in `verification/lean-toolchain` (`lake` on `PATH`), or verify Lean proofs on CI (`lean-verification`).
- **`[BLOCKED] test:Aion.EntityFrameworkCore.PostgreSQL.Test` or `postgres-example` in `full` mode**: Start PostgreSQL 14+ (with `CREATEDB` for tests) and set `AION_TEST_POSTGRES` and `AION_POSTGRES` before re-running.
- **`[BLOCKED] docs` because no `Aion-v*` tag exists**: Fetch release tags locally with `git fetch --tags`.
- **`[FAIL] package-consumers` with `MSB3030` on Windows**: Windows `MAX_PATH` (260 chars) can be exceeded when running `scripts/verify-packages.sh` from a deeply nested directory or worktree. Run from a shorter repository path or enable Windows LongPaths.
- **`[FAIL] docs` with `OSError: [WinError 145]` on Windows**: Transient file-handle cleanup contention in Python `TemporaryDirectory` after `scripts/docs.py` finishes building DocFX and checking links. Remove any leftover `.docfx/tmp*` directory and re-run, or rely on Linux CI (`docs.yml`).

## Testing `Aion.Verify` itself

`Aion.Verify` has its own automated test suite outside `tests/` and `Aion.slnx`:

```bash
dotnet test tools/Aion.Verify.Test/Aion.Verify.Test.csproj -c Release
```
