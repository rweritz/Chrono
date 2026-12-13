using Microsoft.Extensions.Logging;
using Npgsql;

namespace Chrono.Workbench.Persistence;

public sealed class SourcePublication(NpgsqlDataSource database, ILogger<SourcePublication>? logger = null)
{
    public async Task<Guid?> NextAsync(CancellationToken token)
    {
        await using var command = database.CreateCommand("""
            SELECT i.attempt_id FROM source_import i
            JOIN publication_attempt a ON i.attempt_id = a.id
            WHERE i.point_count IS NOT NULL AND a.status = 'Running'
            ORDER BY a.created_at LIMIT 1
            """);
        return (Guid?)await command.ExecuteScalarAsync(token);
    }

    public async Task PublishAsync(Guid attemptId, CancellationToken token)
    {
        var summary = await PointPayload.SummarizeAsync(database, attemptId, token);
        await using var connection = await database.OpenConnectionAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await WorkbenchDatabase.LockWorkspaceAsync(connection, transaction, token);
        await using var check = new NpgsqlCommand("""
            SELECT a.series_id, s.current_version_id IS DISTINCT FROM a.base_version_id OR coalesce(s.archived, false),
                   coalesce(v.payload_hash = $3, false), i.trace_parent
            FROM source_import i JOIN publication_attempt a ON a.id = i.attempt_id
            LEFT JOIN time_series s ON s.id = a.series_id
            LEFT JOIN time_series_version v ON v.id = a.base_version_id
            WHERE i.attempt_id = $1 AND i.point_count = $2 AND a.status = 'Running'
            FOR UPDATE OF i, a
            """, connection, transaction);
        check.Parameters.AddWithValue(attemptId);
        check.Parameters.AddWithValue(summary.Count);
        check.Parameters.AddWithValue(summary.Hash);
        await using var reader = await check.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token))
            throw new InvalidDataException("Staged point count does not match the completed upload.");
        bool initial = reader.IsDBNull(0);
        Guid seriesId = initial ? Guid.NewGuid() : reader.GetGuid(0);
        bool discard = reader.GetBoolean(1) || reader.GetBoolean(2);
        using var source = CalculationTelemetry.Resume("source.publish", reader.IsDBNull(3) ? null : reader.GetString(3));
        source?.SetTag("chrono.attempt.id", attemptId.ToString()).SetTag("chrono.series.id", seriesId.ToString());
        await reader.CloseAsync();

        if (discard)
        {
            // Neither an obsolete base nor a hash identical to that immutable base
            // can publish. Release the workspace lock before cascading point cleanup.
            await transaction.RollbackAsync(token);
            await using var finish = new NpgsqlCommand("""
                WITH discarded AS (
                    DELETE FROM source_import WHERE attempt_id = $1 RETURNING attempt_id
                ), finished AS (
                    UPDATE publication_attempt a SET status =
                        CASE WHEN s.current_version_id = a.base_version_id AND NOT s.archived
                             THEN 'NoChange' ELSE 'Superseded' END
                    FROM discarded d, time_series s
                    WHERE a.id = d.attempt_id AND a.series_id = s.id AND a.status = 'Running'
                    RETURNING a.id, a.status
                ), removed AS (
                    DELETE FROM point_payload WHERE attempt_id IN (SELECT id FROM finished)
                )
                SELECT status FROM finished
                """, connection);
            finish.Parameters.AddWithValue(attemptId);
            var outcome = await finish.ExecuteScalarAsync(token) as string;
            source?.SetTag("chrono.outcome", outcome);
            logger?.LogInformation("Source attempt {AttemptId} series {SeriesId} {Outcome}", attemptId, seriesId, outcome);
            return;
        }

        if (initial)
        {
            await using var create = new NpgsqlCommand("""
                INSERT INTO time_series (id, formula_name, display_name, unit, period, alignment)
                SELECT $2, $3, display_name, unit, period, alignment FROM source_import WHERE attempt_id = $1
                """, connection, transaction);
            create.Parameters.AddWithValue(attemptId);
            create.Parameters.AddWithValue(seriesId);
            create.Parameters.AddWithValue($"s_{seriesId:N}");
            await create.ExecuteNonQueryAsync(token);
        }

        await using var publish = new NpgsqlCommand("""
            INSERT INTO time_series_version
                (id, series_id, attempt_id, point_payload_id, point_count, min_at, max_at, payload_hash,
                 operation, revision_number, predecessor_id, restored_from_version_id)
            SELECT @version, @series, a.id, p.id, @count, @first, @last, @hash,
                   a.operation, coalesce(v.revision_number, 0) + 1, a.base_version_id, a.restored_from_version_id
            FROM publication_attempt a JOIN point_payload p ON p.attempt_id = a.id
            LEFT JOIN time_series_version v ON v.id = a.base_version_id
            WHERE a.id = @attempt;
            UPDATE time_series SET current_version_id = @version WHERE id = @series;
            UPDATE publication_attempt SET status = 'Succeeded', series_id = @series
            WHERE id = @attempt AND status = 'Running';
            DELETE FROM source_import WHERE attempt_id = @attempt;
            """, connection, transaction);
        Guid version = Guid.NewGuid();
        publish.Parameters.AddWithValue("version", version);
        publish.Parameters.AddWithValue("series", seriesId);
        publish.Parameters.AddWithValue("attempt", attemptId);
        publish.Parameters.AddWithValue("count", summary.Count);
        publish.Parameters.AddWithValue("first", summary.First);
        publish.Parameters.AddWithValue("last", summary.Last);
        publish.Parameters.AddWithValue("hash", summary.Hash);
        if (await publish.ExecuteNonQueryAsync(token) != 4)
            throw new InvalidDataException("The private import is no longer available.");
        await CalculationTelemetry.SignalAsync(connection, seriesId, false, token);
        await transaction.CommitAsync(token);
        source?.SetTag("chrono.outcome", "Published").SetTag("chrono.version.id", version.ToString());
        logger?.LogInformation("Published source attempt {AttemptId} series {SeriesId} version {VersionId}",
            attemptId, seriesId, version);
    }
}
