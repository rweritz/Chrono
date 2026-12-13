using Npgsql;
using NpgsqlTypes;

namespace Chrono.Workbench.Persistence;

public sealed record RecoveryResult(Guid[] ExpiredAttempts, int RemovedPayloads);

public sealed partial class CalculationRunner
{
    // Revoking a lease returns the series to the normal eligibility query.
    // Never replay the old bindings. The current target may have changed, a
    // dependency may now be blocked, or publication may already have committed.
    public async Task<RecoveryResult> ReconcileAsync(CancellationToken token)
    {
        await using var expire = database.CreateCommand("""
            WITH expired AS (
                SELECT id FROM publication_attempt
                WHERE status = 'Running' AND formula_revision_id IS NOT NULL
                  AND (lease_expires_at IS NULL OR lease_expires_at <= clock_timestamp())
                FOR UPDATE SKIP LOCKED
            )
            UPDATE publication_attempt a
            SET status = 'Superseded', detail = 'Worker lease expired before publication.'
            FROM expired e WHERE a.id = e.id RETURNING a.id
            """);
        var expired = new List<Guid>();
        await using (var reader = await expire.ExecuteReaderAsync(token))
        {
            while (await reader.ReadAsync(token))
                expired.Add(reader.GetGuid(0));
        }

        return new RecoveryResult(expired.ToArray(), await RemoveCandidatesAsync(null, token));
    }

    // Publication locks the same attempt row. Skip any held by another writer.
    // Source uploads and completed imports belong to the API's durable queue
    // until it releases the reservation, independently of calculation leases.
    private async Task<int> RemoveCandidatesAsync(Guid? attemptId, CancellationToken token,
        NpgsqlConnection? connection = null)
    {
        const string sql = """
            WITH abandoned AS (
                SELECT p.id FROM point_payload p
                JOIN publication_attempt a ON a.id = p.attempt_id
                WHERE ($1 IS NULL OR a.id = $1) AND a.status <> 'Running'
                  AND NOT EXISTS (SELECT FROM source_import i WHERE i.attempt_id = a.id)
                  AND NOT EXISTS (SELECT FROM time_series_version v WHERE v.point_payload_id = p.id)
                FOR UPDATE OF a, p SKIP LOCKED
            )
            DELETE FROM point_payload WHERE id IN (SELECT id FROM abandoned)
            """;
        await using var cleanup = connection is null ? database.CreateCommand(sql) : new NpgsqlCommand(sql, connection);
        cleanup.Parameters.AddWithValue(NpgsqlDbType.Uuid, (object?)attemptId ?? DBNull.Value);
        return await cleanup.ExecuteNonQueryAsync(token);
    }
}
