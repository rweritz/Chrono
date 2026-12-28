using System.Data;
using Npgsql;
using NpgsqlTypes;

namespace Chrono.Workbench.Persistence;

public sealed record WindowTarget(Guid Id, bool IsSeries = false, Guid? PinnedVersionId = null);
public sealed record ColumnVersion(Guid Id, Guid SeriesId, Guid? VersionId, bool Pinned);
public sealed record WindowPosition(DateTime After, ColumnVersion[] Columns);
public sealed record WindowColumn(
    Guid Id, Guid SeriesId, string DisplayName, string Period, string Alignment,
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
        WindowPosition? position, int take, CancellationToken token)
    {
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
            SELECT c.id, s.id, s.display_name, s.period, s.alignment,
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

                bool pinned = reader.GetBoolean(10);
                if (pinned && reader.IsDBNull(5))
                {
                    return null; // A single-series pin must belong to this identity.
                }

                Guid id = reader.GetGuid(0);

                columns.Add(new WindowColumn(
                    id, reader.GetGuid(1), reader.GetString(2),
                    reader.GetString(3),
                    reader.GetString(4), reader.IsDBNull(5) ? null : reader.GetGuid(5),
                    reader.IsDBNull(6) ? null : reader.GetGuid(6), reader.GetString(8),
                    reader.IsDBNull(9) ? null : reader.GetString(9), pinned ? reader.GetGuid(5) : null, reader.GetBoolean(11)));
                if (!reader.IsDBNull(7))
                {
                    payloads.Add(id, reader.GetGuid(7));
                }
            }
            while (await reader.ReadAsync(token));
        }

        List<WindowRow> rows = [];
        if (payloads.Count > 0)
        {
            rows = await ReadRowsAsync(connection, payloads, from, to, position?.After, take, token);
        }
        await transaction.CommitAsync(token);
        return new SheetWindow(columns, rows);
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
