[!INCLUDE [PostgreSQL storage](../../src/Aion.EntityFrameworkCore.PostgreSQL/README.md)]

## Choose a layout

Every series uses one of two layouts. The same methods read and write both.

| Layout | How it stores data | Best for |
| --- | --- | --- |
| **Chunks** (default) | One row per 1,024 aligned slots, with values in a compressed `float8[]` column and `NULL` for gaps | History, bulk loads, long reads and occasional corrections |
| **Points** | One row per observation | Live feeds with constant small appends, irregular series and simple ad hoc SQL |

Chunks need fixed UTC slots. That covers every regular series without a zone and zoned series through the hour. Irregular series and zoned series from half-days upward need points. Aion never switches the layout silently. Saving such a series as chunks throws an exception that names `SeriesStorage.Points`.

Choose the layout in three places:

- Leave the model unconfigured to store new series as chunks.
- Set `DefaultStorage` in `UseAionTimeSeries` to change the default for the whole context.
- Pass a `SeriesStorage` value to `SaveSeriesAsync` to override the default for one series.

Each header records the layout and chunk size of its series. Reads, upserts and later saves use that recorded layout, so changing the default never affects existing series. Passing a different layout to `SaveSeriesAsync` converts the series in the same transaction. Mixing layouts in one database is supported, for example an archive in chunks next to a live feed in points.

### What the trade-off looks like

A throwaway benchmark stored 10 million points, 100 series of 5-minute data with gaps, through EF Core and Npgsql 10.0.4 on PostgreSQL 17.7.

| | Points | Chunks of 1,024 |
| --- | --- | --- |
| Size on disk | 962–1,268 MiB | **58 MiB** |
| Bulk load of 10M points with `COPY` | 13.6 s | **1.0 s** |
| EF read of a full 100k-point series | 40 ms | **8 ms** |
| EF read of one day from one series | 1.3 ms | 0.7–1.3 ms |
| Update one point | **0.2 ms** | 0.3 ms |
| Append one point to each of 100 series | **0.6 ms**, 25 KiB WAL | 3.1 ms, 313 KiB WAL |

The cache was warm, the server was local and values were rounded to 2 decimals, so full-precision values compress less. Each append rewrites a chunk row. About 150,000 rapid appends grew the chunk table from 58 to 498 MiB, faster than autovacuum reclaimed space. Use points for feeds that append continuously. Run `benchmarks/Aion.PostgreSQL.Benchmark` against your own server to compare the layouts for your workload.

## Migrations

The tables belong to your context, so the usual EF tooling creates them.

```sh
dotnet ef migrations add AddAionSeries
dotnet ef database update
```

Both tables are always mapped. Changing `DefaultStorage` later produces no further migration.

## Runnable example

The [PostgreSQL example](https://github.com/rweritz/aion/tree/main/examples/PostgreSQL) creates a temporary database, stores history as chunks and a feed as points, updates and reads them, rolls back a transaction and queries chunk values with `unnest`. Pass a connection string to a PostgreSQL 14 or later server whose user can create databases.

```sh
AION_POSTGRES="Host=localhost;Username=postgres;Password=<password>" dotnet run --project examples/PostgreSQL
```

[Browse the PostgreSQL storage API](xref:Aion.EntityFrameworkCore.PostgreSQL)
