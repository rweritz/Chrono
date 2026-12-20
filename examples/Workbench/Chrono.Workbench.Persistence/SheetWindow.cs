using Chrono.TimeSeries.Formulas;
using System.Data;
using Chrono.TimeSeries;
using Npgsql;
using NpgsqlTypes;

namespace Chrono.Workbench.Persistence;

public sealed record DisplayRollup(string Function, string Period);
public sealed record WindowTarget(Guid Id, bool IsSeries = false, Guid? PinnedVersionId = null);
public sealed record ColumnVersion(Guid Id, Guid SeriesId, Guid? VersionId, bool Pinned);
public sealed record WindowPosition(DateTime After, ColumnVersion[] Columns);
public sealed record WindowColumn(
    Guid Id, Guid SeriesId, string DisplayName, string Unit, string Period, string Alignment,
    Guid? ResolvedVersionId, Guid? CurrentVersionId, string Kind, string? Freshness, Guid? PinnedVersionId, bool Archived = false)
{
    public string Selection => PinnedVersionId.HasValue ? "Pinned" : "FollowCurrent";
    public string Availability => ResolvedVersionId.HasValue ? "Available" : "Unavailable";
    public bool UsingOlderVersion => ResolvedVersionId.HasValue &&
        (ResolvedVersionId != CurrentVersionId || Freshness is "Recalculating" or "Stale" or "Failed");
}

public sealed record WindowRow(DateTime At, Dictionary<Guid, double> Values);
public sealed record SheetWindow(List<WindowColumn> Columns, List<WindowRow> Rows)
{
    public static async Task<SheetWindow?> ReadAsync(
        NpgsqlDataSource database, WindowTarget target, DateTimeOffset? from, DateTimeOffset? to,
        WindowPosition? position, int take, CancellationToken token, DisplayRollup? rollup = null)
    {
        Period period = rollup == null ? Period.NonStandard : FormulaRollups.TargetPeriod(rollup.Period);
        if (rollup != null && (FormulaRollups.ParseFunction(rollup.Function) is null || period == Period.NonStandard))
            throw new FormulaException(new("Choose sum, average, min, max or count and a valid target period.", 0, 0));

        await using var connection = await database.OpenConnectionAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);

        // A continuation carries the original column order and version selection,
        // even when a column has since been removed or its series has advanced.
        await using var query = new NpgsqlCommand("""
            WITH resource AS (
                SELECT id FROM calculation_sheet WHERE NOT @single AND id = @id
                UNION ALL
                SELECT id FROM time_series WHERE @single AND id = @id
            ), selected AS (
                SELECT id, series_id, pinned_version_id AS version_id, selection = 'Pinned' AS pinned, position
                FROM sheet_column WHERE sheet_id = @id AND @first AND NOT @single
                UNION ALL
                SELECT * FROM unnest(@ids, @series, @versions, @pinned) WITH ORDINALITY
            )
            SELECT c.id, s.id, s.display_name, s.unit, s.period, s.alignment,
                   v.id, s.current_version_id, v.point_payload_id, s.kind, state.freshness, c.pinned, s.archived
            FROM resource
            LEFT JOIN selected c ON true
            LEFT JOIN time_series s ON s.id = c.series_id
            LEFT JOIN calculation_state state ON state.series_id = s.id
            LEFT JOIN time_series_version v ON v.series_id = s.id
                AND v.id = CASE WHEN @first AND NOT c.pinned THEN s.current_version_id ELSE c.version_id END
            ORDER BY c.position
            """, connection, transaction);
        ColumnVersion[] selected = position?.Columns ?? (target.IsSeries
            ? [new ColumnVersion(target.Id, target.Id, target.PinnedVersionId, target.PinnedVersionId.HasValue)]
            : []);
        query.Parameters.AddWithValue("id", target.Id);
        query.Parameters.AddWithValue("single", target.IsSeries);
        query.Parameters.AddWithValue("first", position is null);
        query.Parameters.AddWithValue("ids", selected.Select(c => c.Id).ToArray());
        query.Parameters.AddWithValue("series", selected.Select(c => c.SeriesId).ToArray());
        query.Parameters.AddWithValue("versions", selected.Select(c => c.VersionId).ToArray());
        query.Parameters.AddWithValue("pinned", selected.Select(c => c.Pinned).ToArray());

        var columns = new List<WindowColumn>();
        var payloads = new Dictionary<Guid, Guid>();
        await using (var reader = await query.ExecuteReaderAsync(token))
        {
            if (!await reader.ReadAsync(token))
            {
                return null;
            }

            do
            {
                if (reader.IsDBNull(0))
                {
                    break; // An existing sheet with no columns.
                }

                bool pinned = reader.GetBoolean(11);
                if (pinned && reader.IsDBNull(6))
                {
                    return null; // A single-series pin must belong to this identity.
                }

                Guid id = reader.GetGuid(0);
                string sourcePeriod = reader.GetString(4);
                if (rollup != null && !FormulaRollups.Supports(Enum.Parse<Period>(sourcePeriod), period))
                    throw new FormulaException(new(
                        $"Choose a strictly coarser period compatible with every column. Cannot roll up {sourcePeriod} to {period}.", 0, 0));

                columns.Add(new WindowColumn(
                    id, reader.GetGuid(1), reader.GetString(2), rollup?.Function == "count" ? "count" : reader.GetString(3),
                    rollup == null ? sourcePeriod : period.ToString(),
                    reader.GetString(5), reader.IsDBNull(6) ? null : reader.GetGuid(6),
                    reader.IsDBNull(7) ? null : reader.GetGuid(7), reader.GetString(9),
                    reader.IsDBNull(10) ? null : reader.GetString(10), pinned ? reader.GetGuid(6) : null, reader.GetBoolean(12)));
                if (!reader.IsDBNull(8))
                {
                    payloads.Add(id, reader.GetGuid(8));
                }
            }
            while (await reader.ReadAsync(token));
        }

        List<WindowRow> rows = [];
        if (payloads.Count > 0)
        {
            rows = rollup == null
                ? await ReadRowsAsync(connection, payloads, from, to, position?.After, take, token)
                : await ReadRollupAsync(connection, payloads, from, to, position?.After, take, rollup.Function, period, token);
        }
        await transaction.CommitAsync(token);
        return new SheetWindow(columns, rows);
    }

    private static async Task<List<WindowRow>> ReadRollupAsync(
        NpgsqlConnection connection, Dictionary<Guid, Guid> payloads, DateTimeOffset? from, DateTimeOffset? to,
        DateTime? after, int take, string function, Period period, CancellationToken token)
    {
        var start = FormulaRollups.Boundary(after ?? from?.UtcDateTime, period, exclusive: after.HasValue);
        var stop = FormulaRollups.Boundary(to?.UtcDateTime, period);
        if ((start == null && (after != null || from != null)) || start >= stop)
            return [];

        var rows = new List<WindowRow>();
        var buckets = payloads.Keys.ToDictionary(id => id, _ => new RollupAccumulator(function));
        void Emit(DateTime at)
        {
            var cells = new Dictionary<Guid, double>();
            foreach (var (id, bucket) in buckets)
                if (bucket.Finish() is double value)
                    cells.Add(id, value);
            rows.Add(new WindowRow(at, cells));
        }

        // Read a bounded sparse union until we have complete output rows.
        // An input page boundary can split a bucket but never a timestamp.
        const int pageSize = 4096;
        DateTime? current = null, last = null;
        while (true)
        {
            var points = await ReadRowsAsync(connection, payloads, start, stop, last, pageSize, token);
            foreach (var row in points)
            {
                token.ThrowIfCancellationRequested();
                var at = PeriodGrid.FloorToBucket(row.At, period).UtcDateTime;
                if (current is DateTime previous && previous != at)
                {
                    Emit(previous);
                    if (rows.Count == take)
                        return rows;
                }
                current = at;
                foreach (var (id, value) in row.Values)
                    buckets[id].Add(value, row.At);
            }
            if (points.Count < pageSize)
                break;
            last = points[^1].At;
        }

        if (current.HasValue)
            Emit(current.Value);
        return rows;
    }

    private static async Task<List<WindowRow>> ReadRowsAsync(
        NpgsqlConnection connection, Dictionary<Guid, Guid> payloads, DateTimeOffset? from, DateTimeOffset? to,
        DateTime? after, int take, CancellationToken token)
    {
        // Each payload has unique timestamps. Its first N points therefore
        // suffice to construct the first N distinct timestamps of their union.
        await using var query = new NpgsqlCommand("""
            SELECT p.observed_at, array_agg(c.id), array_agg(p.value)
            FROM unnest(@ids, @payloads) AS c(id, payload)
            CROSS JOIN LATERAL (
                SELECT observed_at, value
                FROM time_series_point
                WHERE point_payload_id = c.payload
                  AND observed_at >= coalesce(@start, '-infinity')
                  AND observed_at < coalesce(@stop, 'infinity')
                  AND observed_at > coalesce(@after, '-infinity')
                ORDER BY observed_at
                LIMIT @take
            ) p
            GROUP BY p.observed_at
            ORDER BY p.observed_at
            LIMIT @take
            """, connection);
        query.Parameters.AddWithValue("ids", payloads.Keys.ToArray());
        query.Parameters.AddWithValue("payloads", payloads.Values.ToArray());
        query.Parameters.AddWithValue("start", NpgsqlDbType.TimestampTz, (object?)from ?? DBNull.Value);
        query.Parameters.AddWithValue("stop", NpgsqlDbType.TimestampTz, (object?)to ?? DBNull.Value);
        query.Parameters.AddWithValue("after", NpgsqlDbType.TimestampTz, (object?)after ?? DBNull.Value);
        query.Parameters.AddWithValue("take", take);

        await using var reader = await query.ExecuteReaderAsync(token);
        var rows = new List<WindowRow>();
        while (await reader.ReadAsync(token))
        {
            Guid[] ids = reader.GetFieldValue<Guid[]>(1);
            double[] values = reader.GetFieldValue<double[]>(2);
            var cells = new Dictionary<Guid, double>(ids.Length);
            for (int i = 0; i < ids.Length; i++)
            {
                cells.Add(ids[i], values[i]);
            }

            rows.Add(new WindowRow(reader.GetDateTime(0), cells));
        }

        return rows;
    }
}
