using Npgsql;

namespace Chrono.Workbench.Persistence;

public sealed record CalculationStatus(Guid SeriesId, string DisplayName, Guid? DesiredFormulaRevisionId,
    Guid? CurrentVersionId, string? Freshness, string? Detail, Guid? AttemptId, string? AttemptStatus,
    Guid[] BlockingSeriesIds, int RetryCount, DateTime? NextRetryAt, DateTime? ErrorAt, int? ErrorStart, int? ErrorLength)
{
    public bool CanRetry => Freshness == "Failed";
}

public sealed class CalculationStatuses(NpgsqlDataSource database)
{
    public async Task<List<CalculationStatus>> ReadAsync(Guid[] ids, CancellationToken token)
    {
        await using var connection = await database.OpenConnectionAsync(token);
        return await ReadAsync(connection, ids, token);
    }

    private static async Task<List<CalculationStatus>> ReadAsync(NpgsqlConnection connection, Guid[] ids,
        CancellationToken token)
    {
        await using var query = new NpgsqlCommand("""
            SELECT s.id, s.display_name, s.desired_formula_revision_id, s.current_version_id,
                   c.freshness, c.detail, c.attempt_id, a.status, c.blocking_series_ids,
                   c.retry_count, c.next_retry_at, a.error_at, a.error_start, a.error_length
            FROM time_series s LEFT JOIN calculation_state c ON c.series_id = s.id
            LEFT JOIN publication_attempt a ON a.id = c.attempt_id
            WHERE s.id = ANY($1)
            """, connection);
        query.Parameters.AddWithValue(ids);
        await using var reader = await query.ExecuteReaderAsync(token);
        var statuses = new List<CalculationStatus>();
        while (await reader.ReadAsync(token))
        {
            bool failed = !reader.IsDBNull(4) && reader.GetString(4) == "Failed";
            statuses.Add(new CalculationStatus(reader.GetGuid(0), reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetGuid(2), reader.IsDBNull(3) ? null : reader.GetGuid(3),
                reader.IsDBNull(4) ? null : reader.GetString(4), reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetGuid(6), reader.IsDBNull(7) ? null : reader.GetString(7),
                reader.IsDBNull(8) ? [] : reader.GetFieldValue<Guid[]>(8), reader.IsDBNull(9) ? 0 : reader.GetInt32(9),
                reader.IsDBNull(10) ? null : reader.GetDateTime(10),
                !failed || reader.IsDBNull(11) ? null : reader.GetDateTime(11),
                !failed || reader.IsDBNull(12) ? null : reader.GetInt32(12),
                !failed || reader.IsDBNull(13) ? null : reader.GetInt32(13)));
        }
        return statuses;
    }

    // Serialize retry with graph edits, claims and publication. A stale UI
    // cannot retry a newer failure when it sends the displayed attempt ID.
    public async Task<(bool Accepted, CalculationStatus? Status)> RetryAsync(Guid seriesId, Guid? attemptId,
        CancellationToken token)
    {
        await using var connection = await database.OpenConnectionAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await WorkbenchDatabase.LockWorkspaceAsync(connection, transaction, token);
        var current = (await ReadAsync(connection, [seriesId], token)).SingleOrDefault();
        if (current is not { CanRetry: true, AttemptId: Guid failed } || (attemptId.HasValue && attemptId != failed))
            return (false, current);

        await using var request = new NpgsqlCommand("""
            UPDATE publication_attempt SET manual_retry_at = clock_timestamp()
            WHERE id = $1 AND status = 'Failed' AND next_retry_at IS NULL AND manual_retry_at IS NULL
            """, connection, transaction);
        request.Parameters.AddWithValue(failed);
        if (await request.ExecuteNonQueryAsync(token) != 1)
            return (false, current);

        using var retry = CalculationTelemetry.Traces.StartActivity("calculation.retry");
        retry?.SetTag("chrono.series.id", seriesId.ToString())
            .SetTag("chrono.attempt.id", failed.ToString())
            .SetTag("chrono.revision.id", current.DesiredFormulaRevisionId.ToString());
        await CalculationTelemetry.SignalAsync(connection, seriesId, true, token);
        var scheduled = (await ReadAsync(connection, [seriesId], token)).Single();
        await transaction.CommitAsync(token);
        CalculationTelemetry.Retries.Add(1, new KeyValuePair<string, object?>("mode", "manual"));
        return (true, scheduled);
    }
}
