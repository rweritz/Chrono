using System.Globalization;
using System.Text;
using Chrono.TimeSeries;
using CsvHelper;
using CsvHelper.Configuration;
using Npgsql;
using NpgsqlTypes;

namespace Chrono.Workbench.Persistence;

public sealed class ImportValidationException(string message) : Exception(message);

public static class CsvPointLoader
{
    private const int BatchSize = 4096;
    private readonly record struct Point(DateTimeOffset At, double Value, int Row);

    public static async Task<long> LoadAsync(NpgsqlDataSource database, Guid payloadId, Stream file,
        Period period, string timestampColumn, string valueColumn, CancellationToken token)
    {
        using var text = new StreamReader(file, new UTF8Encoding(true, true),
            detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        using var csv = new CsvReader(text, new CsvConfiguration(CultureInfo.InvariantCulture)
        {
            DetectColumnCountChanges = true,
            ExceptionMessagesContainRawData = false,
            MaxFieldSize = 65536
        });

        var batch = new List<Point>(BatchSize);
        try
        {
            if (!await csv.ReadAsync() || !csv.ReadHeader())
                throw new ImportValidationException("Supply a CSV header and at least one data row.");

            int timestamp = FindColumn(csv.HeaderRecord!, timestampColumn, "timestamp");
            int value = FindColumn(csv.HeaderRecord!, valueColumn, "value");
            long count = 0;
            while (await csv.ReadAsync())
            {
                token.ThrowIfCancellationRequested();
                int row = csv.Parser.Row;
                if (!WorkbenchTimestamp.TryParse(csv.GetField(timestamp), out var at))
                    throw new ImportValidationException(
                        $"Row {row}: use an ISO 8601 timestamp with Z or an explicit offset and microsecond precision.");
                if (!PeriodGeometry.IsAligned(at, period))
                    throw new ImportValidationException($"Row {row}: timestamp must align to the UTC {period} grid.");
                if (!double.TryParse(csv.GetField(value), NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
                    || !double.IsFinite(number))
                    throw new ImportValidationException($"Row {row}: enter a finite number using a decimal point.");

                count++;
                batch.Add(new Point(at, number, row));
                if (batch.Count == BatchSize)
                {
                    await CopyAsync(database, payloadId, batch, token);
                    batch.Clear();
                }
            }

            if (count == 0)
                throw new ImportValidationException("Supply at least one data row after the header.");
            if (batch.Count > 0)
                await CopyAsync(database, payloadId, batch, token);
            return count;
        }
        catch (CsvHelperException)
        {
            throw new ImportValidationException(
                $"Row {csv.Parser.Row}: check CSV quoting, field size and the number of columns against the header.");
        }
        catch (DecoderFallbackException)
        {
            throw new ImportValidationException("Save the CSV as UTF-8 before importing.");
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            int row = await FindDuplicateRowAsync(database, payloadId, batch, token);
            throw new ImportValidationException($"Row {row}: duplicate timestamp. Each UTC instant must appear only once.");
        }
    }

    // COPY rolled back the offending batch. Compare it with both itself and
    // previously committed batches, without keeping the whole upload in memory.
    private static async Task<int> FindDuplicateRowAsync(
        NpgsqlDataSource database, Guid payloadId, List<Point> batch, CancellationToken token)
    {
        await using var query = database.CreateCommand("""
            SELECT max(i.ordinal)
            FROM unnest($2::timestamptz[]) WITH ORDINALITY AS i(at_time, ordinal)
            LEFT JOIN time_series_point p ON p.point_payload_id = $1 AND p.observed_at = i.at_time
            GROUP BY i.at_time HAVING count(*) > 1 OR count(p.observed_at) > 0
            ORDER BY max(i.ordinal) LIMIT 1
            """);
        query.Parameters.AddWithValue(payloadId);
        query.Parameters.AddWithValue(batch.Select(point => point.At.UtcDateTime).ToArray());
        int ordinal = Convert.ToInt32(await query.ExecuteScalarAsync(token));
        return batch[ordinal - 1].Row;
    }

    private static int FindColumn(string[] header, string name, string role)
    {
        int index = Array.IndexOf(header, name);
        if (index < 0 || index != Array.LastIndexOf(header, name))
            throw new ImportValidationException($"The selected {role} column must occur exactly once in the CSV header.");
        return index;
    }

    // One COPY is one transaction. No database connection is held waiting for more upload bytes.
    private static async Task CopyAsync(NpgsqlDataSource database, Guid payloadId, List<Point> batch, CancellationToken token)
    {
        await using var connection = await database.OpenConnectionAsync(token);
        await using var writer = await connection.BeginBinaryImportAsync(
            "COPY time_series_point (point_payload_id, observed_at, value) FROM STDIN (FORMAT BINARY)", token);
        foreach (var point in batch)
        {
            await writer.StartRowAsync(token);
            await writer.WriteAsync(payloadId, NpgsqlDbType.Uuid, token);
            await writer.WriteAsync(point.At, NpgsqlDbType.TimestampTz, token);
            await writer.WriteAsync(point.Value, NpgsqlDbType.Double, token);
        }
        await writer.CompleteAsync(token);
    }
}
