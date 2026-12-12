using System.Buffers.Binary;
using System.Security.Cryptography;
using Npgsql;

namespace Chrono.Workbench.Persistence;

public sealed class SourcePublication(NpgsqlDataSource database)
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
        var summary = await SummarizeAsync(attemptId, token);
        await using var connection = await database.OpenConnectionAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        Guid seriesId = Guid.NewGuid();
        await using var create = new NpgsqlCommand("""
            WITH candidate AS (
                DELETE FROM source_import WHERE attempt_id = $1 AND point_count = $2
                RETURNING display_name, unit, period, alignment
            )
            INSERT INTO time_series (id, formula_name, display_name, unit, period, alignment)
            SELECT $3, $4, display_name, unit, period, alignment FROM candidate
            """, connection, transaction);
        create.Parameters.AddWithValue(attemptId);
        create.Parameters.AddWithValue(summary.Count);
        create.Parameters.AddWithValue(seriesId);
        create.Parameters.AddWithValue($"s_{seriesId:N}");
        if (await create.ExecuteNonQueryAsync(token) != 1)
            throw new InvalidDataException("Staged point count does not match the completed upload.");

        await using var publish = new NpgsqlCommand("""
            INSERT INTO time_series_version
                (id, series_id, attempt_id, point_payload_id, point_count, min_at, max_at, payload_hash)
            SELECT @version, @series, @attempt, id, @count, @first, @last, @hash
            FROM point_payload WHERE attempt_id = @attempt;
            UPDATE time_series SET current_version_id = @version WHERE id = @series;
            UPDATE publication_attempt SET status = 'Succeeded', series_id = @series
            WHERE id = @attempt AND status = 'Running';
            """, connection, transaction);
        publish.Parameters.AddWithValue("version", Guid.NewGuid());
        publish.Parameters.AddWithValue("series", seriesId);
        publish.Parameters.AddWithValue("attempt", attemptId);
        publish.Parameters.AddWithValue("count", summary.Count);
        publish.Parameters.AddWithValue("first", summary.First);
        publish.Parameters.AddWithValue("last", summary.Last);
        publish.Parameters.AddWithValue("hash", summary.Hash);
        if (await publish.ExecuteNonQueryAsync(token) != 3)
            throw new InvalidDataException("The private import is no longer available.");
        await transaction.CommitAsync(token);
    }

    private sealed record Summary(long Count, DateTime First, DateTime Last, byte[] Hash);

    // Hash the staged values in chronological order independently of CSV order,
    // offsets and number formatting. Each record is two big-endian 64-bit words.
    private async Task<Summary> SummarizeAsync(Guid attemptId, CancellationToken token)
    {
        await using var command = database.CreateCommand("""
            SELECT observed_at, value FROM time_series_point
            WHERE point_payload_id = (SELECT id FROM point_payload WHERE attempt_id = $1)
            ORDER BY observed_at
            """);
        command.Parameters.AddWithValue(attemptId);
        await using var reader = await command.ExecuteReaderAsync(token);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] record = new byte[16];
        long count = 0;
        DateTime first = default, last = default;
        while (await reader.ReadAsync(token))
        {
            last = reader.GetDateTime(0);
            if (count++ == 0)
                first = last;
            BinaryPrimitives.WriteInt64BigEndian(record, last.Ticks);
            BinaryPrimitives.WriteDoubleBigEndian(record.AsSpan(8), reader.GetDouble(1));
            hash.AppendData(record);
        }
        return new Summary(count, first, last, hash.GetHashAndReset());
    }
}
