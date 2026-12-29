using Chrono.TimeSeries;
using Npgsql;
using NpgsqlTypes;

namespace Chrono.Workbench.Persistence;

public sealed record SourceUpdate(Guid SeriesId, string Operation, Guid BaseVersionId, Guid? RestoredFromVersionId);

public enum SourceConflict { Missing, Derived, Archived, Stale, InvalidRestore, KeyConflict }

public sealed class SourceConflictException(SourceConflict reason) : Exception
{
    public SourceConflict Reason { get; } = reason;
}

public sealed partial class SourceImports
{
    public async Task<ImportReservation> ReserveUpdateAsync(Guid key, SourceUpdate update, CancellationToken token)
    {
        await using var connection = await database.OpenConnectionAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        // Bind once, without holding the pointer lock across CSV intake. A concurrent
        // advance after this snapshot is detected again in the publication transaction.
        await using var read = new NpgsqlCommand("""
            SELECT s.kind, s.archived, s.period, s.current_version_id, v.id, v.max_at
            FROM time_series s
            LEFT JOIN time_series_version v ON v.series_id = s.id AND v.id = $2
            WHERE s.id = $1
            """, connection, transaction);
        read.Parameters.AddWithValue(update.SeriesId);
        read.Parameters.AddWithValue(update.RestoredFromVersionId ?? update.BaseVersionId);
        await using var reader = await read.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token))
            throw new SourceConflictException(SourceConflict.Missing);
        if (reader.GetString(0) != "Source")
            throw new SourceConflictException(SourceConflict.Derived);
        bool archived = reader.GetBoolean(1);
        var period = Enum.Parse<Granularity>(reader.GetString(2));
        bool stale = reader.IsDBNull(3) || reader.GetGuid(3) != update.BaseVersionId;
        bool missingVersion = reader.IsDBNull(4);
        DateTime? appendAfter = update.Operation == "Append" && !missingVersion ? reader.GetDateTime(5) : null;
        await reader.CloseAsync();

        // A replay must still return its receipt after its own successful publication.
        if (archived || stale || missingVersion)
            return await ReplayAsync(connection, transaction, key, update, token)
                ?? throw new SourceConflictException(archived ? SourceConflict.Archived :
                    stale ? SourceConflict.Stale : SourceConflict.InvalidRestore);

        Guid attemptId = Guid.NewGuid(), payloadId = Guid.NewGuid();
        await using var claim = new NpgsqlCommand("""
            WITH attempt AS (
                INSERT INTO publication_attempt
                    (id, idempotency_key, status, series_id, operation, base_version_id, restored_from_version_id)
                VALUES ($1, $2, 'Running', $3, $4, $5, $6)
                ON CONFLICT (idempotency_key) DO NOTHING RETURNING id
            ), staging AS (
                INSERT INTO source_import (attempt_id) SELECT id FROM attempt
            )
            INSERT INTO point_payload (id, attempt_id) SELECT $7, id FROM attempt
            """, connection, transaction);
        claim.Parameters.AddWithValue(attemptId);
        claim.Parameters.AddWithValue(key);
        claim.Parameters.AddWithValue(update.SeriesId);
        claim.Parameters.AddWithValue(update.Operation);
        claim.Parameters.AddWithValue(update.BaseVersionId);
        claim.Parameters.AddWithValue(NpgsqlDbType.Uuid, (object?)update.RestoredFromVersionId ?? DBNull.Value);
        claim.Parameters.AddWithValue(payloadId);
        if (await claim.ExecuteNonQueryAsync(token) == 0)
            return (await ReplayAsync(connection, transaction, key, update, token))!;

        await transaction.CommitAsync(token);
        return new ImportReservation(attemptId, payloadId, period, appendAfter);
    }

    private static async Task<ImportReservation?> ReplayAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, Guid key, SourceUpdate? update, CancellationToken token)
    {
        await using var replay = new NpgsqlCommand("""
            SELECT id, operation, series_id, base_version_id, restored_from_version_id
            FROM publication_attempt WHERE idempotency_key = $1
            """, connection, transaction);
        replay.Parameters.AddWithValue(key);
        await using var reader = await replay.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token))
            return null;
        if (reader.GetString(1) != (update?.Operation ?? "Initial")
            || (update is not null && (reader.GetGuid(2) != update.SeriesId || reader.GetGuid(3) != update.BaseVersionId
                || (reader.IsDBNull(4) ? (Guid?)null : reader.GetGuid(4)) != update.RestoredFromVersionId)))
            throw new SourceConflictException(SourceConflict.KeyConflict);
        return new ImportReservation(reader.GetGuid(0), null, default);
    }

    // Copy an immutable source in short keyset batches. For corrections, keep
    // untouched rows first, then consume the edits (including explicit deletions).
    public async Task<long> CompletePayloadAsync(Guid payloadId, SourceUpdate update, long uploaded, CancellationToken token)
    {
        if (update.Operation == "Replacement")
            return uploaded;

        Guid version = update.RestoredFromVersionId ?? update.BaseVersionId;
        long count = update.Operation == "Append" ? uploaded : 0;
        DateTime? after = null;
        do
        {
            await using var copy = database.CreateCommand("""
                WITH batch AS MATERIALIZED (
                    SELECT observed_at, value FROM time_series_point
                    WHERE point_payload_id = (SELECT point_payload_id FROM time_series_version WHERE id = $1)
                      AND observed_at > coalesce($2, '-infinity'::timestamptz)
                    ORDER BY observed_at LIMIT $3
                ), copied AS (
                    INSERT INTO time_series_point (point_payload_id, observed_at, value)
                    SELECT $4, b.observed_at, b.value FROM batch b
                    WHERE NOT EXISTS (SELECT FROM source_correction c
                        WHERE c.point_payload_id = $4 AND c.observed_at = b.observed_at)
                    RETURNING observed_at
                )
                SELECT (SELECT max(observed_at) FROM batch), (SELECT count(*) FROM copied)
                """);
            copy.Parameters.AddWithValue(version);
            copy.Parameters.AddWithValue(NpgsqlDbType.TimestampTz, (object?)after ?? DBNull.Value);
            copy.Parameters.AddWithValue(PointPayload.BatchSize);
            copy.Parameters.AddWithValue(payloadId);
            await using var reader = await copy.ExecuteReaderAsync(token);
            await reader.ReadAsync(token);
            after = reader.IsDBNull(0) ? null : reader.GetDateTime(0);
            count += reader.GetInt64(1);
        } while (after.HasValue);

        if (update.Operation == "Correction")
        {
            while (uploaded > 0)
            {
                await using var apply = database.CreateCommand("""
                    WITH edits AS (
                        DELETE FROM source_correction WHERE point_payload_id = $1 AND observed_at IN (
                            SELECT observed_at FROM source_correction WHERE point_payload_id = $1
                            ORDER BY observed_at LIMIT $2)
                        RETURNING observed_at, value
                    ), added AS (
                        INSERT INTO time_series_point (point_payload_id, observed_at, value)
                        SELECT $1, observed_at, value FROM edits WHERE value IS NOT NULL
                        RETURNING observed_at
                    )
                    SELECT (SELECT count(*) FROM edits), (SELECT count(*) FROM added)
                    """);
                apply.Parameters.AddWithValue(payloadId);
                apply.Parameters.AddWithValue(PointPayload.BatchSize);
                await using var reader = await apply.ExecuteReaderAsync(token);
                await reader.ReadAsync(token);
                if (reader.GetInt64(0) == 0)
                    throw new InvalidDataException("Staged edits are incomplete.");
                uploaded -= reader.GetInt64(0);
                count += reader.GetInt64(1);
            }
        }
        if (count == 0)
            throw new ImportValidationException("A source version must contain at least one point.");
        return count;
    }
}
