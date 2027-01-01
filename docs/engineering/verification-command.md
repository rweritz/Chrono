# Verification command (`Aion.Verify`)

`Aion.Verify` is a cross-platform .NET 10 console application in `tools/Aion.Verify` that wraps Aion's Release build and test commands with consistent guardrails and structured reporting. It is kept outside `src/`, `tests/`, and `Aion.slnx` so it introduces no production library references or NuGet packaging changes.

## Available modes

| Mode | Status | Purpose |
| --- | --- | --- |
| `focused` | **Available** | Fresh incremental Release build and explicitly filtered VSTest run for one test project. Works offline after restore without Python or PostgreSQL. |
| `full` | Planned | Reproduce all CI merge checks (configuration, Lean, Release build, packaging, isolated consumers, all test suites, PostgreSQL example, docs). |
| `standard` | Planned | Diff-aware verification for changed files, dependent packages, parity, and scoped review. |
| `mutation` | Planned | Scoped mutation cross-checks (Mutato and Stryker.NET) in isolated builds. |

Existing CI checks (`.github/workflows/ci.yml`, `scripts/check_ci.py`, `scripts/docs.py`, and `scripts/verify-packages.sh`) remain authoritative and unchanged.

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

### CLI options

| Option | Required | Description |
| --- | --- | --- |
| `--project <path>` | Yes | Target test `.csproj` path (relative to repository root or absolute). |
| `--filter <expr>` | Yes | Non-empty VSTest filter expression. |
| `--repo <path>` | No | Repository root (defaults to discovering `Aion.slnx` or `.git` upward). |
| `--restore` | No | Allow NuGet restore during the target build (default is `--no-restore`). |
| `--no-restore` | No | Explicitly disable NuGet restore during build (default). |
| `-h`, `--help` | No | Print usage and available modes. |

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
| `REVIEW` | Reserved for advisory findings that require human judgment (used by upcoming mutation modes). |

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

## Troubleshooting

- **`error NETSDK1004: Assets file '.../obj/project.assets.json' not found`**: Run `dotnet restore Aion.slnx` (or re-run `Aion.Verify` once with `--restore`) before running offline focused checks.
- **`[FAIL] test` with `No tests matched the filter (0 discovered)`**: Verify the test method or class name and filter syntax (for example `FullyQualifiedName~LeanReferenceTest`). `Aion.Verify` intentionally fails empty selections via `RunConfiguration.TreatNoTestsAsError=true` and TRX verification.
- **`[FAIL] test` with `Incorrect format for TestCaseFilter`**: Fix the VSTest filter expression (balanced parentheses, valid operator `=`, `!=`, `~`, `!~`).
- **`[BLOCKED] test` after `[FAIL] build`**: Fix the compiler error or warning shown under `build` (`TreatWarningsAsErrors=true`, excluding `CS1591`). `Aion.Verify` never runs tests against previously compiled binaries.
- **`[SKIPPED] test` and `Overall: INCOMPLETE (exit 1)`**: All tests matched by your filter have `Skip = "..."`. Broaden or change `--filter` so at least one test executes.

## Testing `Aion.Verify` itself

`Aion.Verify` has its own automated test suite outside `tests/` and `Aion.slnx`:

```bash
dotnet test tools/Aion.Verify.Test/Aion.Verify.Test.csproj -c Release
```
