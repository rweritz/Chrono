# Advisory mutation CI for pull requests

Aion publishes advisory mutation testing results for pull requests through a dedicated read-only workflow (`.github/workflows/mutation-advisory.yml`) backed by `Aion.Verify mutation`. It is strictly informational: it enforces **no mutation score threshold**, adds **no mandatory merge gate**, and leaves `.github/workflows/ci.yml` completely unchanged and unconditional.

## Workflow policy and isolation

| Setting | Value | Rationale |
| --- | --- | --- |
| Workflow file | `.github/workflows/mutation-advisory.yml` | Completely separate from `.github/workflows/ci.yml` so standard CI merge checks stay unconditional and fast. |
| Triggers | `pull_request` (`branches: [main]`) and `workflow_dispatch` (`base_ref`, `targets`) | Runs automatically on PRs targeting `main` and allows maintainers to run targeted manual trials. |
| Permissions | `contents: read` (workflow-level) | Read-only token; no PR comments, status writes, or secret access. |
| Checkout | `fetch-depth: 0`, `persist-credentials: false` | Full history ensures `git merge-base` is verifiable; unverified merge bases report `INCOMPLETE` instead of silently passing. |
| Artifact isolation | `artifacts/mutation-advisory` + disposable `artifacts/verify-mutation-stage` | Never touches `artifacts/packages` or shared build outputs. |
| Merge gating | None (no score threshold) | Survivors and uncovered sites are reported as `REVIEW`; failures emit a non-blocking workflow warning while preserving evidence. |

## Timeout and worker budget

The workflow enforces hard bounds so every PR run finishes well inside the 10-minute ceiling while preserving time to publish summaries and upload artifacts:

| Budget layer | Limit | Notes |
| --- | --- | --- |
| Job timeout | `10` minutes | Hard GitHub Actions job ceiling (`timeout-minutes: 10`). |
| Setup & `Aion.Verify` build | `2` minutes | `dotnet tool restore` + `dotnet build tools/Aion.Verify/Aion.Verify.csproj -c Release`. |
| Advisory mutation step | `7` minutes | `timeout-minutes: 7` with `continue-on-error: true`, reserving ~1–2 minutes for summary publication and artifact upload even when a step hits its timeout. |
| Per-tool invocation | `180` seconds (`--mutation-timeout 180`) | Bounds each isolated Mutato `0.9.15` and Stryker.NET `5.2.0` process. |
| Parallel workers | `<= 2` | Mutato runs with `--workers 2`; Stryker.NET runs with `--concurrency 2`. |

Summary publishing (`$GITHUB_STEP_SUMMARY`) and `actions/upload-artifact@v4` both run with `if: always()`. If the verification step fails or times out before writing `summary.md`, the publish step writes a fallback `INCOMPLETE` summary and uploads whatever logs, TRX files, or partial tool reports were captured.

## Running the same pipeline locally

Both CI and local contributors run the same `Aion.Verify mutation` pipeline:

```bash
dotnet tool restore
dotnet build tools/Aion.Verify/Aion.Verify.csproj -c Release

# Diff-scoped advisory run against origin/main
dotnet tools/Aion.Verify/bin/Release/net10.0/Aion.Verify.dll mutation \
  --base origin/main \
  --mutation-output artifacts/mutation-advisory \
  --mutation-timeout 180 \
  --json artifacts/mutation-advisory/verify-report.json \
  --summary artifacts/mutation-advisory/summary.md
```

For test-only changes or targeted checks, pass one or more `--target <path[:start[-end]|:Symbol]>` flags:

```bash
# Core storage slice (Mutato only; Stryker.NET reports NOT RUN)
dotnet tools/Aion.Verify/bin/Release/net10.0/Aion.Verify.dll mutation \
  --base origin/main \
  --target src/Aion/Internal/Storage/SlotWindow.cs:115-129 \
  --mutation-output artifacts/mutation-advisory \
  --summary artifacts/mutation-advisory/summary.md

# Generic arithmetic slice (Mutato + Stryker.NET cross-check)
dotnet tools/Aion.Verify/bin/Release/net10.0/Aion.Verify.dll mutation \
  --base origin/main \
  --target src/Aion/Internal/Operations/NumericSpanOperations.cs:14-19 \
  --mutation-output artifacts/mutation-advisory \
  --summary artifacts/mutation-advisory/summary.md
```

### How scoping works

1. **Merge-base verification**: verifies `<merge-base>` via `git merge-base`. If the base ref cannot be resolved, emits `[INCOMPLETE] selection` (exit `1`) without trusting the diff.
2. **Diff-line expansion**: computes `git diff --unified=0 <merge-base> -- src/Aion/` so both Mutato and Stryker.NET scope to changed lines rather than whole files. Non-arithmetic edits in files like `SlotWindow.cs` (for example `Remove`) do not spuriously trigger Stryker.NET.
3. **Isolated clean Release baseline**: stages a disposable copy of the Core and test projects under `artifacts/verify-mutation-stage/baseline-<run-id>`, runs a clean Release build (`TreatWarningsAsErrors=true`, `WarningsNotAsErrors=CS1591`) and clean Release `dotnet test` with TRX output (`aion-test-baseline.trx`), then deletes the staging directory while retaining logs and TRX under `--mutation-output/baseline/`.
4. **Scoped mutation execution**: runs Mutato `0.9.15` and Stryker.NET `5.2.0` against the clean TRX baseline in separate disposable staging workspaces, reconciling test discovery parity before reporting outcomes.

## Demonstrated scenarios and outcomes

| Scenario | Scope | Expected behavior & observed trial result |
| --- | --- | --- |
| **Changed Core code** | `src/Aion/Internal/Storage/SlotWindow.cs:115-129` | Runs isolated baseline + Mutato `0.9.15` (`11/11` killed, `1096/1096` test identities matched after known-failure exclusions on Windows; `11.1s` Mutato / `17.0s` total). Stryker.NET reports `NOT RUN` because lines `115-129` are outside generic arithmetic. |
| **Generic arithmetic** | `src/Aion/Internal/Operations/NumericSpanOperations.cs:14-19` (`AddOperator<T>`) | Runs isolated baseline + **both** Mutato `0.9.15` (`10.9s`, `REVIEW` on `CanVectorize => true -> false` equivalent hint + explicit note that `AddOperator<T>` `+` operators are not mutated by Mutato) and Stryker.NET `5.2.0` (`35.5s`, `PASS`, `2/2` scalar/vector mutations killed, `1106/1106` discovery matched; `52.6s` total). |
| **Test-only change** | Only `tests/Aion.Test/**` changed | Without `--target`: both mutation checks report `NOT RUN` (`exit 0`) with explicit guidance to supply `--target <src/Aion/...>`. With `--target`: runs scoped baseline and mutation checks against the requested production files/lines. |
| **Empty scope** | No `src/Aion/*.cs` changes and no `--target` (for example docs/CI/tools PRs) | Reports `Overall: NOT RUN` (`exit 0`) in `< 0.5s` without spending runner minutes on builds or mutation runs. |

### Failure paths and unresolved disclosure

Every failure mode is surfaced explicitly in console output, `verify-report.json`, and `summary.md` (`$GITHUB_STEP_SUMMARY`) instead of silently succeeding:

- **Unverified merge base**: `selection` is `INCOMPLETE` (`exit 1`); no mutation tool runs.
- **Baseline build failure or ordinary test failure**: `baseline:build` or `baseline:Aion.Test` is `FAIL` (`exit 1`), mutation checks report `INCOMPLETE`, and `baseline/build.log`, `baseline/test.log`, and `baseline/aion-test-baseline.trx` are still retained and uploaded.
- **Missing baseline TRX**: `baseline:Aion.Test` and mutation checks report `INCOMPLETE` (`exit 1`).
- **Discovery mismatch**: Mutato or Stryker.NET test discovery counts disagreeing with the clean Release TRX baseline report `INCOMPLETE` (`exit 1`).
- **Tool timeout or lost report**: reports `INCOMPLETE` (`exit 1`), preserves stdout/stderr logs and any partial files, and still publishes `$GITHUB_STEP_SUMMARY` and uploads the artifact bundle.
- **Survivors or uncovered mutations**: reported as `REVIEW` (`exit 0`) with file/line details and zero mutation score gating.

## Uploaded artifact layout

Every workflow run uploads `advisory-mutation-evidence` (retained for 14 days) with all available evidence:

```text
artifacts/mutation-advisory/
├── summary.md                        # Markdown summary published to $GITHUB_STEP_SUMMARY
├── verify-report.json                # Machine-readable Aion.Verify report (schemaVersion: 1)
├── aion-verify-console.log           # Full Aion.Verify console output
├── baseline/
│   ├── build.log                     # Isolated Release build log
│   ├── test.log                      # Isolated Release VSTest console log
│   └── aion-test-baseline.trx        # Clean Release VSTest TRX used for discovery parity
├── mutato/                           # Present when Mutato executes
│   ├── mutato-stdout.log
│   ├── mutato-stderr.log
│   ├── mutato-report.json
│   └── mutato-report.html
└── stryker/                          # Present when Stryker.NET executes
    ├── logs/
    │   ├── stryker-console.log
    │   └── trx/*.trx
    └── output/reports/
        ├── mutation-report.json
        └── mutation-report.html
```

## Known limitations

- **No merge gating**: advisory results inform review and follow-up tests; they never enforce a percentage threshold or replace `.github/workflows/ci.yml`.
- **Generic arithmetic coverage split**: Mutato `0.9.15` does not mutate generic `INumber<T>` operators in `NumericSpanOperations`; Stryker.NET `5.2.0` provides advisory cross-checking on those spans.
- **Stryker.NET compile-error discrepancy**: Stryker.NET's project-wide console compile-error total can differ from its JSON report (`in-scope` compile errors are tracked separately and disclosed in the summary).
- **Windows vs Linux timezone baseline**: on `ubuntu-latest` CI, `tests/Aion.Test` runs cleanly (`1106/1106` passing). On Windows machines without matching IANA historical rules for `Pacific/Apia` and `America/Sao_Paulo`, two `CalendarContractTest` cases fail unless explicitly noted with `--known-failure CalendarContractTest` during local trials.
