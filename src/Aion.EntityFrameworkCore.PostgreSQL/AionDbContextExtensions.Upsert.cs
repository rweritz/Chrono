using Microsoft.EntityFrameworkCore;
using NpgsqlTypes;

namespace Aion.EntityFrameworkCore.PostgreSQL;

public static partial class AionDbContextExtensions
{
    /// <summary>Immediately inserts or replaces observations in the series' recorded layout.</summary>
    /// <remarks>If a timestamp occurs more than once, the last value wins.</remarks>
    /// <exception cref="KeyNotFoundException">The series does not exist.</exception>
    public static Task UpsertPointsAsync(this DbContext context, Guid id, IEnumerable<TimeSeriesPoint<double>> points,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(points);

        return SeriesSession.RunAsync(context, write: true, async session =>
        {
            var revision = await session.ReadHeaderAsync(id, lockHeader: true, cancellationToken)
                ?? throw new KeyNotFoundException($"Series '{id}' does not exist.");
            var header = revision.Header;
            var zone = SeriesCalendarStorage.RestoreZone(header.TimeZoneId);
            var chunks = header.Storage == SeriesStorage.Chunks;
            var grid = chunks ? new SeriesChunkGrid(header) : default;
            var observations = new Dictionary<(DateTime Timestamp, int Index), double>();
            foreach (var point in points)
            {
                cancellationToken.ThrowIfCancellationRequested();
                SeriesCalendarStorage.ValidatePrecision(point.Timestamp, nameof(points));
                if (chunks)
                {
                    var (start, index) = grid.Locate(point.Timestamp);
                    observations[(start, index + 1)] = point.Value;
                    continue;
                }

                if (zone is not null && header.Granularity >= Granularity.HalfDay)
                    zone.Validate(point.Timestamp, header.Granularity);
                else if (!PeriodGeometry.IsAligned(point.Timestamp, header.Granularity))
                    throw new ArgumentException($"Timestamp {point.Timestamp:O} is not aligned to {header.Granularity}.", nameof(points));
                observations[(point.Timestamp.UtcDateTime, 0)] = point.Value;
            }

            if (observations.Count == 0)
                return true;

            if (chunks && observations.Count == 1)
            {
                var (slot, value) = observations.Single();
                await using var single = session.Command($"""
                    INSERT INTO {session.Chunks} (series_id, chunk_start, "values")
                    VALUES (@id, @start, array_fill(NULL::float8, ARRAY[@slot - 1]) || ARRAY[@value])
                    ON CONFLICT (series_id, chunk_start) DO UPDATE SET "values"[@slot] = @value
                    """, id);
                single.Parameters.AddWithValue("start", NpgsqlDbType.TimestampTz, slot.Timestamp);
                single.Parameters.AddWithValue("slot", slot.Index);
                single.Parameters.AddWithValue("value", value);
                await single.ExecuteNonQueryAsync(cancellationToken);
                return true;
            }

            var sql = header.Storage switch
            {
                SeriesStorage.Points => $"""
                    INSERT INTO {session.Points} (series_id, timestamp, value)
                    SELECT @id, timestamp, value
                    FROM unnest(@timestamps, @values) AS input(timestamp, value)
                    ORDER BY timestamp
                    ON CONFLICT (series_id, timestamp) DO UPDATE SET value = EXCLUDED.value
                    """,
                SeriesStorage.Chunks => $"""
                    WITH input AS (
                        SELECT * FROM unnest(@timestamps, @slots, @values) AS p(start, slot, value)
                    ), bounds AS (
                        SELECT start, max(slot) AS last_slot FROM input GROUP BY start
                    )
                    INSERT INTO {session.Chunks} AS target (series_id, chunk_start, "values")
                    SELECT @id, bounds.start, array_agg(input.value ORDER BY slots.slot)
                    FROM bounds
                    CROSS JOIN LATERAL generate_series(1, bounds.last_slot) AS slots(slot)
                    LEFT JOIN input ON input.start = bounds.start AND input.slot = slots.slot
                    GROUP BY bounds.start
                    ORDER BY bounds.start
                    ON CONFLICT (series_id, chunk_start) DO UPDATE SET "values" = ARRAY(
                        SELECT coalesce(EXCLUDED."values"[slot], target."values"[slot])
                        FROM generate_series(1, greatest(cardinality(EXCLUDED."values"), cardinality(target."values"))) AS slots(slot)
                        ORDER BY slot
                    )
                    """,
                _ => throw new InvalidOperationException($"Unknown series storage layout {header.Storage}."),
            };
            await using var command = session.Command(sql, id);
            var timestamps = new DateTime[observations.Count];
            var values = new double[observations.Count];
            var slots = chunks ? new int[observations.Count] : null;
            var i = 0;
            foreach (var (slot, value) in observations)
            {
                timestamps[i] = slot.Timestamp;
                values[i] = value;
                if (slots is not null)
                    slots[i] = slot.Index;
                i++;
            }
            command.Parameters.AddWithValue("timestamps", NpgsqlDbType.Array | NpgsqlDbType.TimestampTz, timestamps);
            command.Parameters.AddWithValue("values", NpgsqlDbType.Array | NpgsqlDbType.Double, values);
            if (slots is not null)
                command.Parameters.AddWithValue("slots", NpgsqlDbType.Array | NpgsqlDbType.Integer, slots);
            await command.ExecuteNonQueryAsync(cancellationToken);
            return true;
        }, cancellationToken);
    }
}
