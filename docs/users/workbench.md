# Chrono Workbench

Workbench runs locally for one user. You can import sparse CSV measurements, preview and save arithmetic formulas, and compare published series in a saved calculation sheet.

## Start the workspace

Use the .NET 10 SDK selected by `global.json`, Node.js 24 with npm, and a running Docker engine with Linux containers. From the repository root, run

```sh
npm ci --prefix src/Chrono.Workbench.Web
dotnet run --project src/Chrono.Workbench.AppHost
```

Open the dashboard link printed by Aspire and follow the **web** endpoint. The Angular development server proxies `/api/v1` to the API. Workbench has no authentication. Keep the services on the local machine.

Aspire starts PostgreSQL 17 on the named volume `chrono-workbench-data` and runs the migrations once. If migrations fail, check the **migrations** logs in the dashboard and correct the error before restarting. Both the API and the separate worker require successful migrations. Source publication and reads remain available while the worker is stopped. Saved formulas wait for the worker to calculate their results.

Stop the AppHost with Ctrl+C. Start it again with the same command to reopen your workspace. Keep both the volume and the generated PostgreSQL password in the AppHost user secrets. Back up the database and plan an explicit upgrade before changing the PostgreSQL major version.

## Compare two CSV files

Save the following as `load.csv`.

```csv
when,reading,station
2026-01-01T00:00:00Z,0,North
2026-01-01T02:00:00Z,4.2,North
```

Choose **Import CSV**, select the file, map **when** and **reading**, and enter **Load** and **kW**. Select **Hourly** with **UTC** alignment. Import the series and add it from the library to the sheet. Repeat with a second series named **Solar** using these rows.

```csv
when,reading
2026-01-01T01:00:00Z,1.3
2026-01-01T02:00:00Z,1.7
```

The first row shows a measured zero for Load. A dash marks an absent value. At 02:00 both columns have values. Reload the page to see the saved column order and version IDs. The column menu lets you move or remove columns. Removing a column leaves the source in the library.

## Import and read rules

- Use comma-separated UTF-8 data with a header under 64 KiB. Map one timestamp and one numeric column per import. Use a unique display name and a nonempty unit.
- Include `Z` or an explicit offset on ISO timestamps. Instants are normalized to UTC and must be representable at microsecond precision. All standard periods use Chrono's UTC grid, including Monday weeks. Choose **Irregular** for unrestricted alignment.
- Empty inputs, duplicate instants, misalignment and non-finite numbers fail the entire import. Correct the file and submit a new import. A network retry of an accepted request with the same idempotency key returns the original attempt.
- The API streams points to private PostgreSQL batches. After validation it publishes the complete immutable version, Initial origin and current pointer in one transaction. It retains neither the file nor CSV mapping information. Startup discards interrupted uploads and resumes complete candidates.
- The saved sheet stores ordered Follow Current references. Each window resolves a snapshot of exact versions. Rows are the ordered union of recorded timestamps, with an inclusive start and exclusive end. The default is 200 rows per page, capped at 500. A cursor expires after 30 minutes. Refresh to start a new window.

## Calculate net load

Choose **New formula**, name the result **Net load** and enter `net_load` as its permanent formula name. Insert **Load** from the formula library, type ` - ` and insert **Solar**. The editor uses each series’ permanent formula name. Leave the output unit empty to infer kW.

Preview January 1 through January 2, 2026 UTC. With Intersection, the only shared timestamp is 02:00, where the difference is 2.5 kW. Preview reads at most 500 result points and reports exact input versions. If the preview exceeds its input budget, narrow the interval. Preview saves nothing.

Choose **Save formula**. Workbench persists the desired revision and adds a Follow Current column. If the layout save fails, **Retry column addition** uses the existing series. The worker calculates the full range in the background. Choose **Refresh to latest** when a new version is available. You can edit the desired formula from the column menu. A failed calculation leaves the last successful version available.

Arithmetic uses parentheses and standard precedence. Adding and subtracting series requires matching units. Multiplying or dividing two series needs an explicit output unit. Scalar operations preserve units. Scalar minus series and scalar divided by series are unsupported. Division by zero, non-finite arithmetic and an empty final result fail the calculation.
