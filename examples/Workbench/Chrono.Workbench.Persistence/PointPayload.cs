using System.Buffers.Binary;
using System.Security.Cryptography;
using Npgsql;
using NpgsqlTypes;

namespace Chrono.Workbench.Persistence;

internal static class PointPayload
{
    public const int BatchSize = 4096;

    // One COPY is one transaction. No database connection is held waiting for more upload bytes.
    public static async Task CopyAsync(NpgsqlDataSource database, Guid payloadId,
        IEnumerable<(DateTime At, double Value)> batch, CancellationToken token)
    {
        await using var connection = await database.OpenConnectionAsync(token);
        await using var writer = await connection.BeginBinaryImportAsync(
            "COPY time_series_point (point_payload_id, observed_at, value) FROM STDIN (FORMAT BINARY)", token);
        foreach (var point in batch)
        {
            await writer.StartRowAsync(token);
            await writer.WriteAsync(payloadId, NpgsqlDbType.Uuid, token);
            await writer.WriteAsync(point.At, NpgsqlDbType.TimestampTz, token);
            await writer.WriteAsync(point.Value == 0 ? 0d : point.Value, NpgsqlDbType.Double, token);
        }
        await writer.CompleteAsync(token);
    }

    public sealed record Summary(long Count, DateTime First, DateTime Last, byte[] Hash);

    // Hash the staged values in chronological order independently of input order,
    // offsets and number formatting. Each record is two big-endian 64-bit words.
    public static async Task<Summary> SummarizeAsync(
        NpgsqlDataSource database, Guid attemptId, CancellationToken token)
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
