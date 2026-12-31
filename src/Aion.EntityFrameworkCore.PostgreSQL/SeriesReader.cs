using System.Runtime.CompilerServices;
using NpgsqlTypes;

namespace Aion.EntityFrameworkCore.PostgreSQL;

internal static class SeriesReader
{
    private static readonly long _lastMicrosecond = DateTime.MaxValue.Ticks / 10 * 10;

    public static void ValidateRange(DateTimeOffset? from, DateTimeOffset? to)
    {
        if (from > to)
            throw new ArgumentException("The upper bound must not precede the lower bound.", nameof(to));
    }

    public static async Task<TResult?> ReadConsistentAsync<TResult>(SeriesSession session, Guid id,
        Func<SeriesRevision, Task<TResult>> read, CancellationToken cancellationToken) where TResult : class
    {
        while (await session.ReadHeaderAsync(id, lockHeader: false, cancellationToken) is { } revision)
        {
            try
            {
                return await read(revision);
            }
            catch (SeriesChangedException)
            {
                // A read-committed caller may see a replacement between the header and range queries.
            }
        }

        return null;
    }

    public static async IAsyncEnumerable<TimeSeriesPoint<double>> ReadAsync(SeriesSession session,
        SeriesRevision revision, DateTimeOffset? from, DateTimeOffset? to,
        [EnumeratorCancellation] CancellationToken cancellationToken, int? pointLimit = null)
    {
        var header = revision.Header;
        var (table, time, value, chunks) = session.LayoutFor(header.Storage);
        var grid = chunks ? new SeriesChunkGrid(header) : default;
        var lower = from.HasValue ? $" AND {time} >= @from" : "";
        var upper = to?.UtcTicks <= _lastMicrosecond ? $" AND {time} < @to" : "";
        var limit = pointLimit.HasValue ? $" ORDER BY {time} LIMIT @limit" : "";
        // The left join distinguishes a valid header with no matching observations from a replaced header.
        await using var command = session.Command($"""
            SELECT data.{time}, data.{value}
            FROM {session.Headers} AS header
            LEFT JOIN LATERAL (
                SELECT {time}, {value} FROM {table}
                WHERE series_id = header.id{lower}{upper}{limit}
            ) AS data ON TRUE
            WHERE header.id = @id AND header.xmin = @version
            ORDER BY data.{time}
            """, header.Id);
        command.Parameters.AddWithValue("version", NpgsqlDbType.Xid, revision.Version);
        if (pointLimit is { } count)
        {
            // Each stored chunk has an observation, but the first candidate may precede the lower bound.
            command.Parameters.AddWithValue("limit", chunks ? count + 1 : count);
        }
        if (from is { } start)
        {
            if (start.UtcTicks > _lastMicrosecond)
                yield break;
            command.Parameters.AddWithValue("from", NpgsqlDbType.TimestampTz,
                chunks ? grid.FirstCandidate(start) : CeilingMicrosecond(start));
        }
        if (to is { } end && end.UtcTicks <= _lastMicrosecond)
            command.Parameters.AddWithValue("to", NpgsqlDbType.TimestampTz, CeilingMicrosecond(end));

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            throw new SeriesChangedException();
        if (reader.IsDBNull(0))
            yield break;
        do
        {
            var timestamp = reader.GetDateTime(0);
            if (!chunks)
            {
                yield return new(new DateTimeOffset(timestamp.Ticks, TimeSpan.Zero), reader.GetDouble(1));
                continue;
            }

            var values = reader.GetFieldValue<double?[]>(1);
            var slot = grid.SlotOf(timestamp);
            for (var i = 0; i < values.Length; i++)
            {
                if (values[i] is not { } observation)
                    continue;
                var at = new DateTimeOffset(grid.UtcTicksAt(slot + i), TimeSpan.Zero);
                if (!(at < from || at >= to))
                    yield return new(at, observation);
            }
        } while (await reader.ReadAsync(cancellationToken));
    }

    private static DateTime CeilingMicrosecond(DateTimeOffset timestamp)
    {
        var ticks = timestamp.UtcTicks;
        var remainder = ticks % 10;
        return new DateTime(remainder == 0 ? ticks : ticks + 10 - remainder, DateTimeKind.Utc);
    }
}

internal sealed class SeriesChangedException() : InvalidOperationException("The stored series header changed while reading.");
