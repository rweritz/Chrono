using Chrono.TimeSeries;
using Npgsql;
using NpgsqlTypes;

namespace Chrono.Workbench.Persistence;

public sealed record SourceDescription(string DisplayName, string Unit, Period Period)
{
    public string Alignment => Period == Period.NonStandard ? "Unrestricted" : "UTC";
}

public sealed record ImportAttempt(Guid AttemptId, string Status, Guid? SeriesId, Guid? VersionId, string? Detail);
public sealed record ImportReservation(Guid AttemptId, Guid? NewPayloadId, Period Period, DateTime? AppendAfter = null);

public sealed partial class SourceImports(NpgsqlDataSource database)
{
    public async Task<ImportAttempt?> GetAsync(Guid attemptId, CancellationToken token)
    {
        await using var command = database.CreateCommand("""
            SELECT a.status, a.series_id, v.id, a.detail
            FROM publication_attempt a LEFT JOIN time_series_version v ON v.attempt_id = a.id
            WHERE a.id = $1
            """);
        command.Parameters.AddWithValue(attemptId);
        await using var reader = await command.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token))
            return null;
        return new ImportAttempt(attemptId, reader.GetString(0),
            reader.IsDBNull(1) ? null : reader.GetGuid(1),
            reader.IsDBNull(2) ? null : reader.GetGuid(2),
            reader.IsDBNull(3) ? null : reader.GetString(3));
    }

    // Only the request that wins the key receives a writable payload. A name conflict
    // rolls the reservation back, so the caller can correct the name and retry.
    public async Task<ImportReservation?> ReserveAsync(Guid key, SourceDescription source, CancellationToken token)
    {
        await using var connection = await database.OpenConnectionAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        // A derived-series create must also honor an in-flight import reservation.
        await WorkbenchDatabase.LockWorkspaceAsync(connection, transaction, token);
        Guid attemptId = Guid.NewGuid();
        await using var claim = new NpgsqlCommand("""
            INSERT INTO publication_attempt (id, idempotency_key, status) VALUES ($1, $2, 'Running')
            ON CONFLICT (idempotency_key) DO NOTHING
            """, connection, transaction);
        claim.Parameters.AddWithValue(attemptId);
        claim.Parameters.AddWithValue(key);
        if (await claim.ExecuteNonQueryAsync(token) == 0)
            return await ReplayAsync(connection, transaction, key, null, token);

        await using var reserve = new NpgsqlCommand("""
            INSERT INTO source_import (attempt_id, display_name, unit, period, alignment)
            VALUES ($1, $2, $3, $4, $5) ON CONFLICT (display_name) DO NOTHING
            """, connection, transaction);
        reserve.Parameters.AddWithValue(attemptId);
        reserve.Parameters.AddWithValue(source.DisplayName);
        reserve.Parameters.AddWithValue(source.Unit);
        reserve.Parameters.AddWithValue(source.Period.ToString());
        reserve.Parameters.AddWithValue(source.Alignment);
        if (await reserve.ExecuteNonQueryAsync(token) == 0)
            return null;

        // Check published names after acquiring the reservation. A concurrent
        // publication can only release its reservation once its series is visible.
        Guid payloadId = Guid.NewGuid();
        await using var payload = new NpgsqlCommand("""
            INSERT INTO point_payload (id, attempt_id)
            SELECT $1, $2 WHERE NOT EXISTS (SELECT FROM time_series WHERE display_name = $3)
            """, connection, transaction);
        payload.Parameters.AddWithValue(payloadId);
        payload.Parameters.AddWithValue(attemptId);
        payload.Parameters.AddWithValue(source.DisplayName);
        if (await payload.ExecuteNonQueryAsync(token) == 0)
            return null;

        await transaction.CommitAsync(token);
        return new ImportReservation(attemptId, payloadId, source.Period);
    }

    public async Task FinishUploadAsync(Guid attemptId, long count, CancellationToken token)
    {
        await using var command = database.CreateCommand(
            "UPDATE source_import SET point_count = $2, trace_parent = $3 WHERE attempt_id = $1");
        command.Parameters.AddWithValue(attemptId);
        command.Parameters.AddWithValue(count);
        command.Parameters.AddWithValue(NpgsqlDbType.Text, (object?)CalculationTelemetry.TraceParent ?? DBNull.Value);
        System.Diagnostics.Activity.Current?.SetTag("chrono.attempt.id", attemptId.ToString());
        await command.ExecuteNonQueryAsync(token);
    }

    // On startup the single API cannot have any active uploads. Keep completed
    // candidates for publication, and discard only interrupted streams.
    public Task RecoverAsync(CancellationToken token) =>
        DiscardAsync(null, "The upload was interrupted. Import the file again.", token);

    public Task FailAsync(Guid attemptId, string detail) =>
        DiscardAsync(attemptId, detail, CancellationToken.None);

    private async Task DiscardAsync(Guid? attemptId, string detail, CancellationToken token)
    {
        await using var command = database.CreateCommand("""
            WITH discarded AS (
                DELETE FROM source_import
                WHERE attempt_id = $1 OR ($1 IS NULL AND point_count IS NULL)
                RETURNING attempt_id
            ), failed AS (
                UPDATE publication_attempt SET status = 'Failed', detail = $2
                WHERE id IN (SELECT attempt_id FROM discarded)
                RETURNING id
            )
            DELETE FROM point_payload WHERE attempt_id IN (SELECT id FROM failed)
            """);
        command.Parameters.AddWithValue(NpgsqlDbType.Uuid, (object?)attemptId ?? DBNull.Value);
        command.Parameters.AddWithValue(detail);
        await command.ExecuteNonQueryAsync(token);
    }
}
