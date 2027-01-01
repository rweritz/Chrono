---
name: verify-aion
description: "Run Aion.Verify standard, focused, or full verification for Aion changes, preserve ADR 0006 timestamp and assertion parity, supply --target for test-only edits, and disclose every unresolved outcome (FAIL, BLOCKED, INCOMPLETE, REVIEW, NOT RUN). Use before finishing implementation work or when verifying a branch or worktree."
---

Verify changes in `Aion` using `tools/Aion.Verify` and report exact evidence without hiding unresolved checks.

## 1. Choose the verification mode

- **Edit loop (`focused`)**: Use while iterating on a single bug or feature to run a fresh Release build and explicitly filtered VSTest suite.
  ```bash
  dotnet build tools/Aion.Verify/Aion.Verify.csproj -c Release
  dotnet tools/Aion.Verify/bin/Release/net10.0/Aion.Verify.dll focused \
    --project tests/Aion.Test/Aion.Test.csproj \
    --filter "FullyQualifiedName~<TestMethodName>"
  ```
- **Before completing implementation (`standard`)**: Required before wrapping up implementation work. Computes impact from a verified Git merge base (`origin/main` / `main`, or explicit `--base <ref>`) plus committed, staged, unstaged, and untracked files, runs impacted solution checks and ADR 0006 parity, and runs scoped isolated `mutation:mutato` and `mutation:stryker` cross-checks for changed or targeted Core code.
  ```bash
  dotnet build tools/Aion.Verify/Aion.Verify.csproj -c Release
  dotnet tools/Aion.Verify/bin/Release/net10.0/Aion.Verify.dll standard
  ```
- **Full local CI reproduction (`full`)**: Use when you need complete CI verification independent of the Git diff (for example release prep or cross-cutting refactors).
  ```bash
  dotnet tools/Aion.Verify/bin/Release/net10.0/Aion.Verify.dll full
  ```
- **Advisory mutation (`mutation`)**: Standalone diff-scoped or `--target`-scoped isolated Mutato `0.9.15` + Stryker.NET `5.2.0` pipeline with Markdown summary output (matches `.github/workflows/mutation-advisory.yml`).
  ```bash
  dotnet tools/Aion.Verify/bin/Release/net10.0/Aion.Verify.dll mutation --base origin/main
  ```
- **Weekly rotation (`weekly`)**: Deterministic 4-slice advisory rotation running expanded bounded FsCheck property samples and isolated mutation checks (matches `.github/workflows/weekly-verification.yml`).
  ```bash
  dotnet tools/Aion.Verify/bin/Release/net10.0/Aion.Verify.dll weekly
  ```

## 2. Handle special cases explicitly

- **Test-only edits**: Pass repeatable `--target <production-path>` pointing at the production file(s) under test so `standard` mode broadens dependent checks and prepares scoped mutation targets.
  ```bash
  dotnet tools/Aion.Verify/bin/Release/net10.0/Aion.Verify.dll standard \
    --target src/Aion/TimeSeriesMath.cs
  ```
- **Stacked or custom base branch**: Pass `--base <ref>` whenever `origin/main` is not the intended merge base. Never ignore an unverified merge base (`INCOMPLETE`).
- **Machine-readable report**: Pass `--json <file-path>` to write matching JSON alongside console output, or `--format json` (or `--json -`) to write JSON to stdout.
- **Known pre-existing failures**: Pass `--known-failure <TestNamePrefix>` to distinguish known pre-existing host failures from unexpected regressions while still keeping `FAIL` non-passing.
- **Offline runs**: Pass `--no-restore` only after `dotnet restore Aion.slnx` has already populated the local cache and no `.csproj` / package props changed.

## 3. Interpret and disclose every outcome

Always report the exact command run, revision and merge base, selected scope, aggregate test counts, and overall outcome. **Explicitly disclose every check whose outcome is not `PASS`**:

- **`FAIL`**: Fix before completing work, or report the exact failing test/build error if pre-existing and out of scope (never re-label as pass).
- **`BLOCKED`**: Name the missing local prerequisite (for example `lake` for Lean, `AION_TEST_POSTGRES` / `AION_POSTGRES` for PostgreSQL, `bash`, or release tags) and note that CI remains authoritative for that check.
- **`INCOMPLETE`**: Never treat as passing. Resolve unverified merge base (`--base <ref>`), empty diff (`--target <path>` or `full`), or skipped/unparsed test evidence.
- **`REVIEW`**: Report advisory findings (such as surviving or uncovered mutations from `mutation:mutato` or `mutation:stryker`) for human judgment.
- **`NOT RUN`**: Disclose checks that were not executed because their scope was empty (for example `mutation:mutato` or `mutation:stryker` when no Core or generic arithmetic files were in scope).

## 4. Guardrails

- Never claim verification passed if any check is `FAIL`, `BLOCKED`, or `INCOMPLETE`.
- Never bypass `Aion.Verify` freshness guarantees with stale `--no-build` test runs.
- Existing GitHub Actions CI workflows (`.github/workflows/ci.yml` and `.github/workflows/docs.yml`) remain unconditional and authoritative for every PR.
