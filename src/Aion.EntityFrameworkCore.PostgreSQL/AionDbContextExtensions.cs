using Microsoft.EntityFrameworkCore;
using NpgsqlTypes;

namespace Aion.EntityFrameworkCore.PostgreSQL;

/// <summary>Persists native double time series using a consumer's PostgreSQL context.</summary>
public static partial class AionDbContextExtensions
{
    /// <summary>Immediately replaces or creates a series using binary COPY in the current EF transaction, if any.</summary>
    /// <remarks>An explicit layout overrides the stored layout or the context default. No call to SaveChanges is needed.</remarks>
    public static Task SaveSeriesAsync(this DbContext context, Guid id, TimeSeries<double> series,
        SeriesStorage? storage = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(series);
        if (storage is { } layout && !Enum.IsDefined(layout))
            throw new ArgumentOutOfRangeException(nameof(storage));
        var zone = SeriesCalendarStorage.GetPersistableZone(series.Calendar);

        return SeriesSession.RunAsync(context, write: true, async session =>
        {
            var defaultStorage = storage ?? AionModelBuilderExtensions.GetDefaultStorage(context.Model);
            await using var claim = session.Command($"""
                INSERT INTO {session.Headers} AS header (id, granularity, storage, chunk_size, is_utc_rollup)
                VALUES (@id, @granularity, @storage, @size, FALSE)
                ON CONFLICT (id) DO UPDATE SET id = EXCLUDED.id
                RETURNING storage
                """, id);
            claim.Parameters.AddWithValue("granularity", (int)series.Granularity);
            claim.Parameters.AddWithValue("storage", (int)defaultStorage);
            claim.Parameters.AddWithValue("size", SeriesHeader.SlotsPerChunk);
            var existing = (SeriesStorage)(int)(await claim.ExecuteScalarAsync(cancellationToken))!;
            var selected = storage ?? existing;
            SeriesCalendarStorage.ValidateLayout(selected, series.Granularity, zone);

            await using var remove = session.Command($"DELETE FROM {TableFor(session, existing)} WHERE series_id = @id", id);
            await remove.ExecuteNonQueryAsync(cancellationToken);
            await using var metadata = session.Command($"""
                UPDATE {session.Headers}
                SET granularity = @granularity, time_zone_id = @zone, storage = @storage,
                    chunk_size = @size, is_utc_rollup = @rollup
                WHERE id = @id
                """, id);
            metadata.Parameters.AddWithValue("granularity", (int)series.Granularity);
            metadata.Parameters.AddWithValue("zone", NpgsqlDbType.Text, (object?)zone ?? DBNull.Value);
            metadata.Parameters.AddWithValue("storage", (int)selected);
            metadata.Parameters.AddWithValue("size", SeriesHeader.SlotsPerChunk);
            metadata.Parameters.AddWithValue("rollup", series.IsUtcRollup);
            await metadata.ExecuteNonQueryAsync(cancellationToken);

            var header = new SeriesHeader { Id = id, Granularity = series.Granularity, Storage = selected };
            await CopyAsync(session, header, series, cancellationToken);
            return true;
        }, cancellationToken);
    }

    /// <summary>Loads a stored series or returns null if the ID does not exist.</summary>
    /// <remarks>The range is half-open: from is inclusive and to is exclusive. A null endpoint is unbounded.</remarks>
    public static Task<TimeSeries<double>?> LoadSeriesAsync(this DbContext context, Guid id,
        DateTimeOffset? from = null, DateTimeOffset? to = null, CancellationToken cancellationToken = default)
    {
        if (from > to)
            throw new ArgumentException("The upper bound must not precede the lower bound.", nameof(to));

        return SeriesSession.RunAsync<TimeSeries<double>?>(context, write: false, async session =>
        {
            while (await session.ReadHeaderAsync(id, lockHeader: false, cancellationToken) is { } revision)
            {
                var header = revision.Header;
                var series = TimeSeries<double>.RestoreWithCalendar(header.Granularity, TimeSeriesProfile.MemoryEfficient,
                    SeriesCalendarStorage.RestoreZone(header.TimeZoneId), header.IsUtcRollup);
                if (from.HasValue && from == to)
                    return series;

                try
                {
                    await foreach (var point in SeriesReader.ReadAsync(session, revision, from, to, cancellationToken))
                        series.Set(point.Timestamp, point.Value);
                    return series;
                }
                catch (SeriesChangedException)
                {
                    // A read-committed caller may see a replacement between the header and range queries.
                }
            }
            return null;
        }, cancellationToken);
    }

    /// <summary>Immediately deletes a series and its observations; an absent ID is a no-op.</summary>
    public static Task DeleteSeriesAsync(this DbContext context, Guid id, CancellationToken cancellationToken = default) =>
        SeriesSession.RunAsync(context, write: true, async session =>
        {
            await using var command = session.Command($"DELETE FROM {session.Headers} WHERE id = @id", id);
            return await command.ExecuteNonQueryAsync(cancellationToken);
        }, cancellationToken);

    private static string TableFor(SeriesSession session, SeriesStorage storage) => storage switch
    {
        SeriesStorage.Chunks => session.Chunks,
        SeriesStorage.Points => session.Points,
        _ => throw new InvalidOperationException($"Unknown series storage layout {storage}."),
    };

    private static async Task CopyAsync(SeriesSession session, SeriesHeader header, TimeSeries<double> series,
        CancellationToken cancellationToken)
    {
        var chunks = header.Storage == SeriesStorage.Chunks;
        var columns = chunks ? "chunk_start, \"values\"" : "timestamp, value";
        await using var writer = await session.Connection.BeginBinaryImportAsync(
            $"COPY {TableFor(session, header.Storage)} (series_id, {columns}) FROM STDIN (FORMAT BINARY)", cancellationToken);

        if (chunks)
        {
            var grid = new SeriesChunkGrid(header);
            var values = new double?[header.ChunkSize];
            var start = default(DateTime);
            var length = 0;
            foreach (var point in series.GetUtcPoints())
            {
                var (next, index) = grid.Locate(point.Timestamp);
                if (length != 0 && start != next)
                {
                    await WriteChunkAsync();
                    Array.Clear(values, 0, length);
                }
                start = next;
                values[index] = point.Value;
                length = index + 1;
            }
            if (length != 0)
                await WriteChunkAsync();

            async Task WriteChunkAsync()
            {
                await StartRowAsync(start);
                await writer.WriteAsync(values[..length], NpgsqlDbType.Array | NpgsqlDbType.Double, cancellationToken);
            }
        }
        else
        {
            foreach (var point in series.GetUtcPoints())
            {
                SeriesCalendarStorage.ValidatePrecision(point.Timestamp, nameof(series));
                await StartRowAsync(point.Timestamp.UtcDateTime);
                await writer.WriteAsync(point.Value, NpgsqlDbType.Double, cancellationToken);
            }
        }
        await writer.CompleteAsync(cancellationToken);

        async Task StartRowAsync(DateTime timestamp)
        {
            await writer.StartRowAsync(cancellationToken);
            await writer.WriteAsync(header.Id, NpgsqlDbType.Uuid, cancellationToken);
            await writer.WriteAsync(timestamp, NpgsqlDbType.TimestampTz, cancellationToken);
        }
    }
}
