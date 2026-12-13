# Diagnose Workbench calculations

Start [Workbench](workbench.md#start-the-workspace) and open the Aspire dashboard printed by the AppHost. **Resources** shows the local process state and health. The API and worker both wait for migrations to finish successfully. If either fails to start, inspect **postgres** and the **migrations** exit code and logs first.

## Check service health

Use the endpoint for each resource in Aspire. The worker serves only local health probes. The Angular proxy forwards API requests only.

| Resource | Liveness | Readiness | Ready when |
| --- | --- | --- | --- |
| api | `/api/v1/alive` | `/api/v1/health` | PostgreSQL answers a query. |
| worker | `/alive` | `/health` | PostgreSQL answers, the scheduler has sampled the queue in the last 45 seconds and eligible work is progressing. |

Liveness checks only that a running process can answer. A failed readiness probe returns HTTP 503 with `Unhealthy`. The API keeps serving status and published versions when the worker is stopped. A formula error affects the series and its dependents. Both services can remain healthy.

## Follow one calculation

1. Get the series ID from Workbench or `GET /api/v1/series`. Read `GET /api/v1/series/{id}/status` for the latest desired revision, attempt, blocking series, retry time and last published version. These records survive a restart.
2. In **Structured logs**, filter the API and worker by `SeriesId` or `AttemptId`. Open the linked trace. `calculation.definition`, `source.publish` and `calculation.retry` identify the trigger. When several changes arrive together, the worker follows the latest trigger for each series.
3. In **Traces**, inspect `calculation.run` for the dependency binding, retry count and outcome. `chrono.inputs` pairs each direct input series ID with its exact version ID. Compare `calculation.stage` and `calculation.publish` durations to distinguish evaluation and staging from the guarded commit. A superseded or cancelled attempt publishes nothing. `NoChange` schedules no work.
4. For a **Failed** series, read the diagnostic in Workbench and correct the formula or input. Retry the latest eligible failure after a temporary problem clears. For **Stale**, follow the blocking series first. Automatic retries wait 5, 30 and 120 seconds. Workbench keeps previous published values available throughout.

Workbench telemetry records identifiers, timing and outcome categories. It excludes expression text and raw measurements. Use the version history in Workbench for exact lineage. Aspire receives local OpenTelemetry data while the AppHost runs. Dashboard history can be lost when it restarts.

## Investigate a delay

In **Metrics**, select the **worker** resource and the `Chrono.Workbench` meter. For manual retries, also check **api**. Metric dimensions are limited to outcome, failure category and retry mode.

| Metric | Interpretation |
| --- | --- |
| `chrono.queue.depth`, `chrono.queue.oldest_eligible` | Eligible count and longest wait in seconds, sampled at startup and every 10 seconds. Running work, dependency waits and future retries are excluded. Short queues can clear between samples. |
| `chrono.calculation.attempts`, `chrono.calculation.duration` | Attempt count by outcome and elapsed seconds. Compare the rate of published attempts with queue growth. |
| `chrono.calculation.failures`, `chrono.calculation.retries` | Failures grouped by formula, transient or lease category, plus automatic and manual retries. |
| `chrono.leases.expired` | Claims reclaimed during reconciliation. Search warnings for the affected attempt IDs. |
| `chrono.cleanup.runs`, `chrono.cleanup.payloads` | Successful and failed reconciliation passes and the count of abandoned payloads removed by those passes. |

The worker warns and fails readiness when eligible work has waited at least 60 seconds with no completion for 60 seconds. Check for long running attempts and database availability before restarting **worker** in Aspire. The worker renews 30-second leases. At startup and every 10 seconds it reclaims expired work and rechecks the latest target. The former owner cannot publish after losing its lease.

Two consecutive reconciliation failures raise a warning. Check PostgreSQL health, storage space and worker logs. Restore database availability and let reconciliation run again. Cleanup skips active candidates and published references. Keep the PostgreSQL data volume intact and leave cleanup and publication to Workbench.
