# Workbench scale validation

This Release workload exercises the same CSV loader, source publisher, formula definitions, calculation runner, sheet store and window reader used by Workbench. It runs them in a .NET process against real PostgreSQL. Times include database access over loopback. HTTP, JSON transport, browser rendering and worker polling delays are outside the measurement.

## Reproduce

Use the repository's .NET 10 SDK and Docker. From the repository root, start a disposable local PostgreSQL 17 container. The example uses an in-memory filesystem to match the run below. Allow space for data, indexes, WAL and queries. Use a fresh database for every run. Do not connect any other worker or application to it.

```bash
set -e
docker run --name chrono-scale -d -p 127.0.0.1:55432:5432 \
  --tmpfs /var/lib/postgresql/data:size=3600m \
  -e POSTGRES_PASSWORD=scale-local -e POSTGRES_DB=chrono_scale \
  postgres:17 -c max_wal_size=512MB -c shared_buffers=128MB
until docker exec chrono-scale pg_isready -h 127.0.0.1 -U postgres -d chrono_scale; do sleep 1; done
export CHRONO_SCALE_DATABASE='Host=127.0.0.1;Port=55432;Database=chrono_scale;Username=postgres;Password=scale-local;Timeout=120;Command Timeout=600'
project=benchmarks/Chrono.Workbench.Scale
dotnet build "$project" -c Release
dotnet run --no-build -c Release --project "$project" -- seed > seed.jsonl
dotnet run --no-build -c Release --project "$project" -- measure > measure.jsonl
tail -n 1 seed.jsonl
tail -n 1 measure.jsonl
```

For a quick smoke test, add `--smoke` after both `seed` and `measure`. This keeps all 100 series and reduces each to 1,000 points. Each phase must exit zero with a final `passed` record. A failed assertion stops the run. There is no performance pass threshold. Keep stdout as JSON Lines and progress on stderr. When finished, `docker rm -f chrono-scale` discards this container and its temporary data.

## Fixture and checks

* The zero-based source index is `i` and the slot is `k`. Starting at 2024-01-01 00:00 UTC, 110,000 five-minute slots omit `(9701 + i + k) % 11 == 0`. The remaining readings are `(9701 + 31*i + 17*k) % 1000` kW. Different sources have staggered gaps and explicit zeros. Publication IDs are opaque and change between runs.
* Seed publishes 96 sources through CSV. Measure adds two chains, source 0 → d96 → d98 and source 1 → d97 → d99. Each hop adds 1 with Intersection. This produces exactly 100 × 100,000 current points.
* The runner captures a wide window, replaces source 0 with readings increased by 1,000, then stages and publishes the same change to source 1 while the worker recalculates. A reader alternates fresh requests and continuations of the original window until both chains settle. It verifies versions, gaps and values during publication. It checks the original continuation again after all six new versions are visible. Both history checks verify counts and exact direct dependency versions.
* Current and pinned reads use two and 100 columns with 200 rows at five evenly spaced starts. Pins select every first version, including six historical versions. Each full scan reads 220 pages of 500 union rows and verifies all 10 million values, timestamps and gaps. Each daily sum reads all 100 columns over the same interval and checks each bucket, including the final partial day, against the generated readings.
* Page samples time `SheetWindow.ReadAsync` through materialization, excluding validation. Scan time sums its page samples. Each worker sample measures a complete `RunOnceAsync`. Seed times include fixture generation. Replacement load times start after CSV generation and include staging through upload completion. Publication includes hashing and commit. Concurrent wall time includes checks and the final continuation. Peak RSS and cumulative managed allocation refer to the current .NET process including the driver. Database bytes come from `pg_database_size` and point-table bytes include indexes. WAL and server memory are separate.

## Release baseline

The [seed log](https://github.com/rweritz/Chrono/blob/main/docs/validation/scale/seed.jsonl) and [measurement log](https://github.com/rweritz/Chrono/blob/main/docs/validation/scale/measure.jsonl) contain the raw samples. Both phases ran on Debian 13 x86-64, AMD EPYC 9V74, a shared two-CPU quota and 8 GiB cgroup memory limit, with .NET SDK 10.0.104 and runtime 10.0.4. PostgreSQL 17.12 ran in Docker with a 3,600 MiB tmpfs, 128 MiB shared buffers, 4 MiB work memory, 512 MiB maximum WAL size, JIT, fsync, full-page writes and synchronous commit enabled.

This was a shared development machine with other builds and tests. The seed used an earlier Release build of the same generator and schema while the measurement code was in development. The second phase used a fresh process against the retained data. No cache flush or warm-up was performed. These timings describe one run, including contention and first-use costs. The in-memory filesystem limits their relevance to durable disk performance.

### Observations

| Window workload | Current | Pinned |
| --- | ---: | ---: |
| 2 columns × 200 rows, median of five | 46.1 ms | 148.1 ms |
| 100 columns × 200 rows, median of five | 243.2 ms | 598.2 ms |
| Full 10-million-point scan | 154.35 s | 144.41 s |
| Full daily sum, 382 rows | 169.42 s | 78.22 s |

Seeding took 333.37 s. Initial calculations took 95.36 s in total.

| Source | Replacement load | Publish |
| --- | ---: | ---: |
| 0 | 35.04 s | 1.69 s |
| 1 | 28.41 s | 0.42 s |

The concurrent phase took 127.15 s. Worker iterations took 29.94, 16.95, 26.14, 15.85 s in order. The reader checked 157 fresh pages and 158 continuations with median read times of 306.9 ms and 307.1 ms, respectively.

Peak process RSS reached 106.7 MiB in seed and 129.7 MiB in measure. The database grew from 8.2 MiB after migrations to 1,268.0 MiB at 10 million points. With 106 versions and 10.6 million stored points, it reached 1,344.4 MiB, a further 76.4 MiB.

Both phases passed. Each scan checked 110,000 timestamp rows, including missing cells. The original continuation retained its readings through both replacements and all four recalculations. Afterward, the pinned scan reproduced the original values and gaps.
