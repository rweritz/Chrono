# Chrono Workbench

Workbench runs locally for one user. Import sparse CSV measurements, arrange them on named calculation sheets and save formulas that recalculate when their inputs change. You can compare versions side by side and trace any published result back to its inputs.

## Start the workspace

Use the .NET 10 SDK selected by `global.json`, Node.js 24 with npm, and a running Docker engine with Linux containers. From the repository root, run

```sh
npm ci --prefix examples/Workbench/Chrono.Workbench.Web
dotnet run --project examples/Workbench/Chrono.Workbench.AppHost
```

Open the dashboard link printed by Aspire and follow the **web** endpoint. The Angular development server proxies `/api/v1` to the API. Workbench has no authentication. Keep the services on the local machine.

Aspire starts PostgreSQL 17 on the named volume `chrono-workbench-data` and runs the migrations once. If migrations fail, check the **migrations** logs in the dashboard and correct the error before restarting. Both the API and the separate worker require successful migrations. Source publication and reads remain available while the worker is stopped. Saved formulas wait for the worker to calculate their results.

Stop the AppHost with Ctrl+C. Start it again with the same command to reopen your workspace. Keep both the volume and the generated PostgreSQL password in the AppHost user secrets. Back up the database and plan an explicit upgrade before changing the PostgreSQL major version.

## Create a series by hand

Choose **New series**, enter a unique name and select a period. Enter a UTC timestamp and a value. **Add point** suggests the next timestamp for regular periods. Choose **Create series**, then select the series in the library to add it to the sheet. To change it later, choose **Update source** and select **Manual entry**.

The theme follows your system initially. The sun or moon button switches between light and dark and remembers the choice in this browser.

## Compare two CSV files

Save the following as `load-hourly.csv`.

```csv
when,reading,station
2026-01-01T00:00:00Z,0,North
2026-01-01T02:00:00Z,4.2,North
```

Choose **Import CSV**, select the file, map **when** and **reading**, and enter **Load**. Select **Hourly** with **UTC** alignment. Import the series and add it from the library to the sheet. Repeat with a second series named **Solar** using these rows from `solar-hourly.csv`.

```csv
when,reading
2026-01-01T01:00:00Z,1.3
2026-01-01T02:00:00Z,1.7
```

The first row shows a measured zero for Load. A dash marks an absent value. At 02:00 both columns have values. Reload the page to see the saved column order and version IDs. The column menu lets you move or remove columns. Removing a column leaves the source in the library.

## Import and read rules

- Use comma-separated UTF-8 data with a header under 64 KiB. Map one timestamp and one numeric column per import. Use a unique display name.
- Include `Z` or an explicit offset on ISO timestamps. Instants are normalized to UTC and must be representable at microsecond precision. All standard periods use Chrono's UTC grid, including Monday weeks. Choose **Irregular** for unrestricted alignment.
- Empty inputs, duplicate instants, misalignment and non-finite numbers fail the entire import. Correct the file and submit a new import. A network retry of an accepted request with the same idempotency key returns the original attempt.
- The API streams points to private PostgreSQL batches. After validation it publishes the complete immutable version, Initial origin and current pointer in one transaction. It retains neither the file nor CSV mapping information. Startup discards interrupted uploads and resumes complete candidates.

## Arrange and browse sheets

Select **New sheet** beside the title and enter a unique name. Use the title list to switch between layouts. **Sheet options** lets you rename or delete the selected sheet. Deleting even the last sheet leaves every series, formula and published version in the library.

On upgrade, Workbench trims titles to 200 characters and adds numbered suffixes to duplicates. The sheets keep their columns and version selections.

- Select a series to append it, or drag it to the insertion marker. A sheet holds up to 100 data columns. The UTC timestamp stays on the left.
- To work by keyboard, use Tab to reach a series menu, choose **Insert at position…** and select the column to insert before. Use the column menu for **Move left**, **Move right** or **Remove column**. In **Grid**, you can also drag column headers.
- Choose **Table** for an accessible table with **Previous page** and **Next page**, or **Grid** for continuous scrolling. Both views use the same columns and versions. Each page or block contains up to 200 rows, one per distinct recorded timestamp.
- To jump to a date, select **All dates** and set a UTC range. The start is included and the end is excluded. Leave either field blank for an open range.

Workbench saves each layout change automatically. Wait for **Saved** before closing the tab. If another tab changed the sheet first, review the reloaded layout and choose **Reapply change** or **Discard change**.

**Follow Current** selects the latest published version when you open a window. Scrolling, paging and switching views keep that snapshot. **Refresh to latest** updates all following columns together and preserves pins. Changing the range, applying a roll-up or saving a layout also starts a fresh window. If a paging cursor expires after 30 minutes, choose **Restart window**.

### Organize the library

Workbench derives a permanent formula name when you create or import a series. It lowercases ASCII letters, converts spaces to underscores and keeps digits and drops punctuation. For example, **Hallo1 Test** becomes `hallo1_test`. Leading underscores are removed so the name starts with a letter. A leading digit gets a prefix, so **123** becomes `series_123`. If no letters or digits remain, Workbench uses `series`. When a name is taken, Workbench adds `_a`, `_b` and so on. The library shows the assigned name.

Search by display name or formula name. In the series menu, **Rename series** changes the display name everywhere. The formula name stays bound to the same series, even if you reuse its old display name for another import.

**Archive series** hides a series from the default library and new formula picker. Existing sheet columns and saved references remain intact. Select **Include archived** to find the series, open **Version history** or add a historical comparison to a sheet. Archived series keep their names and cannot be renamed or edited. Archival is permanent in this release.

## Calculate net load

Choose **New formula** and name the result **Net load**. Workbench assigns `net_load` if it is available. Insert **Load** from the formula library, type ` - ` and insert **Solar**. The editor uses each series’ permanent formula name.

Set **From** to January 1 and **To** to January 2, 2026 UTC. Try **Preview** with each missing-value policy. The policy applies at each operation between two series.

| Policy | Result for Load minus Solar |
| --- | --- |
| Intersection | Only 02:00 is shared, giving 2.5. |
| Union with zero | Substitute zero for each missing operand. The three results are 0, −1.3 and 2.5. |
| Throw | Report the first unmatched timestamp, 00:00, where Solar is absent. |

Return to **Intersection** before saving. Preview shows up to 500 points. Expand **Preview input versions** to see exactly what was read. Narrow the interval if the preview exceeds its input budget. The full calculation can still encounter errors outside the preview or use newer inputs.

Choose **Save formula**. Workbench persists the desired revision and adds a Follow Current column. If the layout save fails, **Retry column addition** uses the existing series. The worker calculates the full range in the background. Choose **Refresh to latest** when a new version is available. You can edit the desired formula from the column menu. A failed calculation leaves the last successful version available.

Write one expression without a leading `=`. Parentheses, unary signs and standard arithmetic precedence apply. Series operands must have the same period and alignment. Scalar minus series and scalar divided by series are unsupported. The final result must be a series.

Editing opens the latest desired definition. Changing the policy saves a new revision. Formatting-only changes schedule no work. If someone saved in another tab, compare your draft with the latest definition before choosing **Keep draft for next save** or **Load latest formula**.

## Summarize by period

For a temporary daily view, choose **Roll-up**, **average**, **1d** and **Apply**. The first Load file averages to 2.1 because both the measured zero and 4.2 count. Open the roll-up again and choose **Raw values** to return. This view creates no series or version.

For a reusable result, create a formula such as `average(net_load, 1d)`. Use `sum`, `average`, `min`, `max` or `count`. Count gives the number of present points. Empty buckets are omitted.

Choose a strictly coarser period along one of these paths. You may skip steps. A display roll-up must work for every column.

- `5m → 15m → 30m → 1h → 12h → 1d → 1w`
- Follow the same path to `1d`, then `1mo → 3mo → 6mo → 1y`.

Weeks begin Monday at midnight UTC and cannot roll up to months. Calendar periods begin at midnight UTC on their first day. A range includes buckets whose start falls in that range. Each included bucket uses all its recorded points, even those past the end of the selected range.

## Correct a reading and compare versions

Add Load to the sheet a second time. In the second column’s menu, choose **Choose version** and pin v1. In the first column, choose **Update source**, select **Correction**, and upload this CSV.

```csv
when,reading
2026-01-01T02:00:00Z,5.2
```

Map the same columns and choose **Publish version**. Once Net load is Current, choose **Refresh to latest**. At 02:00 the following Load column shows 5.2, its pinned copy still shows 4.2, and Net load is now 3.5. Scroll or page before refreshing to keep inspecting the same snapshot. Pins survive refresh and reload.

Choose **View origin** on Net load. Open a direct input to inspect the exact version used by that calculation. You can trace the source back to its predecessor and, after a restore, to the version that supplied the restored data. Editing a formula always opens its latest saved definition.

| Update | Effect |
| --- | --- |
| Append | Add only timestamps strictly after the last recorded point. |
| Correction | Add or replace the specified readings. Leave a value blank to delete that timestamp. |
| Replacement | Replace the entire series with the uploaded points, including any gaps in the new file. |
| Restore | Copy an earlier version into a new publication. |

Every result must still have at least one valid point. Identical results leave the source version unchanged. If another tab publishes first, refresh and check the new base before resubmitting. A changed input can produce a new calculated version even when the numbers stay the same.

## Resolve calculation problems

Select the status in a derived column or choose **Calculation status** in the library. Status describes the desired formula and current inputs. The column can still show a pinned version, an earlier snapshot or the last successful values. **Unavailable** means the window has no published version for that column.

| Status | What to do |
| --- | --- |
| Current | The latest publication reflects the desired formula and inputs. Refresh to see it in a following column. |
| Recalculating | Work is queued, waiting for inputs, running or waiting for an automatic retry. Check the next retry time. Temporary failures get up to three retries after delays of 5, 30 and 120 seconds. |
| Failed | Review the diagnostic, timestamp and formula position when available. Correct the input or formula, or choose **Retry calculation** when offered. Division by zero, non-finite results and empty results require attention. |
| Stale | An upstream calculation failed. Resolve or retry the listed blocker first. Independent calculations continue. |

Workbench checks visible statuses automatically. If work stops progressing, check the API and worker separately in Aspire. Restart a stopped worker there. The worker recovers interrupted work and removes abandoned private data while preserving published history. See [Workbench operations](workbench-operations.md) for health checks, traces and queue metrics, and [scale validation](../validation/scale/README.md) for the repeatable local workload.
