using System.Globalization;
using System.Text;
using Chrono.TimeSeries;
using CsvHelper;
using CsvHelper.Configuration;
using Npgsql;

namespace Chrono.Workbench.Persistence;

public sealed class ImportValidationException(string message) : Exception(message);

public static class CsvPointLoader
{
    private readonly record struct Point(DateTime At, double? Value, int Row);

    public static async Task<long> LoadAsync(NpgsqlDataSource database, Guid payloadId, Stream file,
        Granularity period, string timestampColumn, string valueColumn, CancellationToken token,
        bool correction = false, DateTime? appendAfter = null)
    {
        using var text = new StreamReader(file, new UTF8Encoding(true, true),
            detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        using var csv = new CsvReader(text, new CsvConfiguration(CultureInfo.InvariantCulture)
        {
            DetectColumnCountChanges = true,
            ExceptionMessagesContainRawData = false,
            MaxFieldSize = 65536
        });

        var batch = new List<Point>(PointPayload.BatchSize);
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
                if (!PeriodGrid.IsAligned(at, period))
                    throw new ImportValidationException($"Row {row}: timestamp must align to the UTC {period} grid.");
                if (appendAfter.HasValue && at.UtcDateTime <= appendAfter.Value)
                    throw new ImportValidationException($"Row {row}: append timestamps must be after the last point.");
                string? field = csv.GetField(value);
                double? measurement = null;
                if (!correction || field != "")
                {
                    if (!double.TryParse(field, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
                        || !double.IsFinite(number))
                        throw new ImportValidationException($"Row {row}: enter a finite number using a decimal point.");
                    measurement = number == 0 ? 0d : number;
                }

                count++;
                batch.Add(new Point(at.UtcDateTime, measurement, row));
                if (batch.Count == PointPayload.BatchSize)
                {
                    await WriteBatchAsync(database, payloadId, batch, correction, token);
                    batch.Clear();
                }
            }

            if (count == 0)
                throw new ImportValidationException("Supply at least one data row after the header.");
            if (batch.Count > 0)
                await WriteBatchAsync(database, payloadId, batch, correction, token);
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
            int row = await FindDuplicateRowAsync(database, payloadId, batch, correction, token);
            throw new ImportValidationException($"Row {row}: duplicate timestamp. Each UTC instant must appear only once.");
        }
    }

    private static async Task WriteBatchAsync(NpgsqlDataSource database, Guid payloadId, List<Point> batch,
        bool correction, CancellationToken token)
    {
        if (!correction)
        {
            await PointPayload.CopyAsync(database, payloadId, batch.Select(p => (p.At, p.Value!.Value)), token);
            return;
        }

        await using var command = database.CreateCommand("""
            INSERT INTO source_correction (point_payload_id, observed_at, value)
            SELECT $1, * FROM unnest($2::timestamptz[], $3::float8[])
            """);
        command.Parameters.AddWithValue(payloadId);
        command.Parameters.AddWithValue(batch.Select(p => p.At).ToArray());
        command.Parameters.AddWithValue(batch.Select(p => p.Value).ToArray());
        await command.ExecuteNonQueryAsync(token);
    }

    // COPY rolled back the offending batch. Compare it with both itself and
    // previously committed batches, without keeping the whole upload in memory.
    private static async Task<int> FindDuplicateRowAsync(
        NpgsqlDataSource database, Guid payloadId, List<Point> batch, bool correction, CancellationToken token)
    {
        string table = correction ? "source_correction" : "time_series_point";
        await using var query = database.CreateCommand($"""
            SELECT max(i.ordinal)
            FROM unnest($2::timestamptz[]) WITH ORDINALITY AS i(at_time, ordinal)
            LEFT JOIN {table} p ON p.point_payload_id = $1 AND p.observed_at = i.at_time
            GROUP BY i.at_time HAVING count(*) > 1 OR count(p.observed_at) > 0
            ORDER BY max(i.ordinal) LIMIT 1
            """);
        query.Parameters.AddWithValue(payloadId);
        query.Parameters.AddWithValue(batch.Select(point => point.At).ToArray());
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
}
