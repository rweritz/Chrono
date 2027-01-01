# Agent Instructions

## Project principle

Keep the public Core API minimal and domain-agnostic. Before adding a public type, member or option to `Aion`, explain the general time series need and why existing APIs fall short. Keep application policies in the consuming app or companion package. Apply the [Core API design questions](CONTRIBUTING.md#core-api-design) during implementation and review.

## Build & Test Commands

```bash
# Build
dotnet build Aion.slnx
dotnet build Aion.slnx -c Release

# Test (all)
dotnet test tests/Aion.Test/Aion.Test.csproj

# Test (single test by name)
dotnet test tests/Aion.Test/Aion.Test.csproj --filter "FullyQualifiedName~<TestMethodName>"

# Focused verification (fresh Release build + filtered VSTest + structured report)
dotnet build tools/Aion.Verify/Aion.Verify.csproj -c Release
dotnet tools/Aion.Verify/bin/Release/net10.0/Aion.Verify.dll focused --project tests/Aion.Test/Aion.Test.csproj --filter "FullyQualifiedName~<TestMethodName>"

# Standard verification (diff-aware checks from verified merge base + working tree; required before finishing implementation work)
dotnet tools/Aion.Verify/bin/Release/net10.0/Aion.Verify.dll standard

# Standard verification for test-only edits (point at the production target) + matching JSON report
dotnet tools/Aion.Verify/bin/Release/net10.0/Aion.Verify.dll standard --target src/Aion/TimeSeriesMath.cs --json artifacts/verify-report.json

# Full verification (reproduce complete CI checks locally; reports blocked prerequisites explicitly)
dotnet tools/Aion.Verify/bin/Release/net10.0/Aion.Verify.dll full

# Benchmarks (must run Release)
dotnet run --project benchmarks/Aion.Benchmark/Aion.Benchmark.csproj -c Release
```

Before completing implementation work, run `Aion.Verify standard` (using the `verify-aion` skill in `.agents/skills/verify-aion/`), supply `--target <path>` for test-only changes, and explicitly disclose every non-`PASS` outcome (`FAIL`, `BLOCKED`, `INCOMPLETE`, `REVIEW`, `NOT RUN`) in your summary. For setup, selection rules, JSON schema, outcomes, timings and troubleshooting of `Aion.Verify`, see [the verification command guide](docs/engineering/verification-command.md).

## Documentation

Update public XML comments, guides and runnable examples with API changes. Keep unreleased features in preview. Follow [the publishing guide](docs/publishing.md) and run `python scripts/docs.py` after `dotnet tool restore`. Never commit generated API metadata or site output.

## Architecture

Aion is a .NET 10 library for numeric time series. `TimeSeries<T>.Create` is the factory for regular periods. `CreateIrregular()` and `Granularity.NonStandard` select internal sorted arrays. The shared read contract is `IReadOnlyTimeSeries<T>`.

All regular profiles use explicit observations. A point assignment writes one value. A segment fills a half-open interval and gaps break runs. Internal storage lives under `src/Aion/Internal/Storage`.

| Profile | Regular storage |
| --- | --- |
| `Performance` (default) | Contiguous slot window and presence bitset |
| `Balanced` | Adaptive pages with compression of completed blocks |
| `MemoryEfficient` | Adaptive pages with eager edit compaction and uniform page compression |

**Period geometry** - factory grids and unzoned roll-ups use the canonical UTC geometry in `PeriodGeometry`. Weeks start on Monday. `NonStandard` accepts arbitrary instants. Zoned roll-ups through the hour use elapsed UTC time. From half-days onward, `AggregationPlan` resolves local boundaries using the selected provider. Results retain that calendar and store the actual UTC starts.

**Timestamp APIs** - the optional `Aion.NodaTime` package shares the native storage and numeric operations. Implement public changes in both timestamp APIs, including their assertion packages. Follow the [parity ADR](docs/adr/0006-timestamp-api-parity.md) and record deliberate exceptions with a reason in [`PublicApiParityTest`](tests/Aion.NodaTime.Assertions.Test/PublicApiParityTest.cs). Bounded stepwise series cover every slot in an inclusive range. Run the linked contract tests in both test projects and use `bash scripts/verify-packages.sh` to check isolated NuGet consumers.

**Generators** - `TimeSeriesGenerator` and `NodaTimeSeriesGenerator` offer the same patterns and options. Pattern values go in the factory call, and one immutable builder handles the schedule, seed, zone and profile. The NodaTime builders delegate to the native ones, so add new patterns to both. Shared algorithms live under `src/Aion/Internal/Generation`.

**Benchmark focus** - current benchmark coverage is organized by workload scenario: dense fixed-step, gapped fixed-step, sparse irregular, calendar-period, repeated values, and mixed-profile operations. The benchmark project uses `BenchmarkSwitcher` so filters such as `--filter *DenseFixedStep*` can run individual scenarios.

## Conventions

- **Namespaces**: `Aion` (core), `Aion.Formulas`, `Aion.NodaTime`, `Aion.EntityFrameworkCore.PostgreSQL`
- **Private fields**: underscore-prefixed (`_keys`, `_values`, `_reference`)
- **Test classes**: named `[ClassName]Test`; use xUnit `[Fact]` with FluentAssertions
- **Custom assertions**: `TimeSeriesAssertions<T>` in `Aion.Assertions` supports `series.Should()` on `TimeSeries<T>` and `IReadOnlyTimeSeries<T>`
- **Nullable + implicit usings** are enabled in all three projects
- **Benchmark classes** are scenario-focused types with `[Benchmark]`-attributed public methods; `Program.cs` runs all discovered benchmarks by default and honors BenchmarkDotNet CLI filters when arguments are provided.

## Pull Request Titles

- **PR titles must use Conventional Commits** because squash merges use the PR title as the commit message.
- **Format**: `<type>[optional scope]: <description>`
- **Allowed types**: `feat`, `fix`, `docs`, `style`, `refactor`, `perf`, `test`, `build`, `ci`, `chore`, `revert`
- **Rule of thumb**: use `feat` for user-visible capability, `fix` for bug fixes, and `docs` for documentation-only changes.
- **Examples**: `feat: add bounded stepwise time series`, `fix(storage): preserve trailing value on contiguous expansion`, `docs: clarify sparse versus stepwise aggregation`
- **When creating or editing a PR, always set a compliant title immediately** instead of relying on a later manual fix.

## Agent Skills

### Issue tracker

Issues are tracked in this repo's GitHub Issues. See `docs/agents/issue-tracker.md`.

### Triage labels

The triage label vocabulary uses the canonical labels `needs-triage`, `needs-info`, `ready-for-agent`, `ready-for-human`, and `wontfix`. See `docs/agents/triage-labels.md`.

### Domain docs

Domain docs use a single-context layout. See `docs/agents/domain.md`.
