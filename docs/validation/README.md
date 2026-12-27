# Workbench v1 release checks

Run the regression suite on a clean checkout before measuring performance. The [CI workflow](https://github.com/rweritz/Chrono/blob/main/.github/workflows/ci.yml) runs the same suites for each pull request. The [scale workload](scale/README.md) runs separately on a fresh database and records raw results.

## Run locally

Use Bash, the .NET 10 SDK from `global.json`, Node.js 24, npm, curl and Docker with Linux containers. Leave localhost ports 5187 and 4217 available. On Linux, install Playwright's browser dependencies if needed with `npx playwright install-deps chromium` from the web project after installing its packages. From the repository root, run

```bash
(
  set -euo pipefail
  web=examples/Workbench/Chrono.Workbench.Web
  npm ci --prefix "$web"
  npm run build --prefix "$web"
  (cd "$web" && npx playwright install chromium)
  dotnet build Chrono.slnx -c Release
  api= worker=
  pg=$(docker run --rm -d -p 127.0.0.1::5432 -e POSTGRES_PASSWORD=local-test \
    -e POSTGRES_DB=browser_test postgres:17)
  cleanup() {
    if [[ -n ${worker:-} ]]; then kill "$worker" || true; fi
    if [[ -n ${api:-} ]]; then kill "$api" || true; fi
    docker stop "$pg" >/dev/null
  }
  trap cleanup EXIT
  for i in {1..60}; do
    if docker exec "$pg" pg_isready -h 127.0.0.1 -U postgres; then break; fi
    sleep 1
  done
  port=$(docker port "$pg" 5432/tcp)
  server="Host=127.0.0.1;Port=${port##*:};Username=postgres;Password=local-test"
  export WORKBENCH_TEST_POSTGRES="$server;Database=postgres"
  for suite in Chrono.TimeSeries.Test Chrono.TimeSeries.Named.Test Chrono.TimeSeries.Formulas.Test Chrono.Testing.Test Chrono.Workbench.Test Chrono.Workbench.StartupTest; do
    dotnet test "tests/$suite" -c Release --no-build --logger trx --results-directory TestResults
  done
  export ConnectionStrings__workbench="$server;Database=browser_test"
  export API_URL=http://127.0.0.1:5187
  dotnet run --project examples/Workbench/Chrono.Workbench.Migrations --no-build -c Release
  dotnet run --project examples/Workbench/Chrono.Workbench.Api --no-build -c Release --no-launch-profile -- --urls "$API_URL" &
  api=$!
  dotnet run --project examples/Workbench/Chrono.Workbench.Worker --no-build -c Release &
  worker=$!
  curl --retry 30 --retry-delay 1 --retry-connrefused --fail "$API_URL/api/v1/health"
  npm run e2e --prefix "$web"
)
```

The command exits on the first failure. Check the .NET summaries and TRX files under `TestResults`, then Playwright's pass count and any failure context under `examples/Workbench/Chrono.Workbench.Web/test-results`. The API tests create and drop isolated databases, including one they deliberately take offline. Aspire uses disposable named volumes. Start every browser run with a fresh `browser_test` database because the first composition scenario expects an empty default sheet.

## Expected outcomes

| Check | Evidence |
| --- | --- |
| Domain and API | Arithmetic, UTC bucket boundaries, sparse windows, previews, immutable versions and exact input origins agree. Bad requests and stale writes leave saved state intact. |
| Recovery | PostgreSQL tests interrupt the second COPY batch and the commit, revoke a lease and retry cleanup. Earlier results stay readable. A restarted runner produces exactly one complete version. The tests check the persisted 5, 30 and 120 second delays before making each retry due. |
| Startup and health | A failed migration prevents both services starting. Restart preserves a sheet with the worker offline. Lost database readiness and stalled scheduling are distinct from calculation failures. |
| Browser | Import, keyboard composition, drag and drop, scrolling, paging, reload, conflicts, pinning and origin traversal use the running API. The release scenario checks a failed upstream, retry, correction and transient roll-up. |

In the release scenario, the east series has readings 0 and 7 on May 1, 2038 and 3 on May 3. The west series has 2 and 4 at midnight on those days. Union with zero gives daily sums of 9 and 7, with no May 2 row. Throw fails on the unmatched 02:00 reading. The prior totals and their doubles remain visible after retry and reload. Switching to Intersection gives 2 and 7, then 4 and 14 downstream. A temporary monthly count shows 3, 2 and 2. Reload restores the raw rows and the same published versions.
