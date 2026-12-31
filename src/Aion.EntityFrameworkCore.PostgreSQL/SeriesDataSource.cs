using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Point = Aion.TimeSeriesPoint<double>;

namespace Aion.EntityFrameworkCore.PostgreSQL;

public static partial class AionDbContextExtensions
{
    /// <summary>Creates a chronological formula input source over both stored series layouts.</summary>
    /// <remarks>
    /// Missing IDs are treated as empty inputs. Each page uses the context's current transaction
    /// or its own read snapshot. Use a repeatable-read transaction for a snapshot across pages.
    /// Keep the context alive and do not use it concurrently while reading.
    /// </remarks>
    public static ISeriesDataSource<double> CreateSeriesDataSource(this DbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return new SeriesDataSource(context);
    }
}

internal sealed class SeriesDataSource(DbContext context) : ISeriesDataSource<double>
{
    private const int MaxTimestampsPerPage = 1024;

    public async IAsyncEnumerable<SeriesBatch<double>> ReadAsync(IReadOnlyCollection<Guid> seriesIds,
        DateTimeOffset? from, DateTimeOffset? to, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(seriesIds);
        SeriesReader.ValidateRange(from, to);
        cancellationToken.ThrowIfCancellationRequested();

        var ids = seriesIds.Distinct().ToArray();
        while (ids.Length > 0 && (!from.HasValue || from != to))
        {
            var start = from;
            var (batch, nextFrom) = await SeriesSession.RunAsync(context, write: false,
                session => ReadPageAsync(session, ids, start, to, cancellationToken), cancellationToken);
            if (batch is null)
                yield break;

            yield return batch;
            if (nextFrom is null)
                yield break;
            from = nextFrom;
        }
    }

    private static async Task<(SeriesBatch<double>? Batch, DateTimeOffset? NextFrom)> ReadPageAsync(
        SeriesSession session, Guid[] ids, DateTimeOffset? from, DateTimeOffset? to,
        CancellationToken cancellationToken)
    {
        var inputs = new Dictionary<Guid, IEnumerable<Point>>(ids.Length);
        var queue = new PriorityQueue<(List<Point> Candidates, int Index, List<Point> Output), DateTimeOffset>();
        foreach (var id in ids)
        {
            var output = new List<Point>();
            inputs.Add(id, output);
            var candidates = await ReadCandidatesAsync(session, id, from, to, cancellationToken);
            if (candidates is { Count: > 0 })
                queue.Enqueue((candidates, 0, output), candidates[0].Timestamp);
        }

        // A series contributes at most one point per timestamp, regardless of its stored layout.
        DateTimeOffset? last = null;
        var groups = 0;
        while (queue.TryDequeue(out var next, out var time))
        {
            if (time != last)
            {
                if (groups == MaxTimestampsPerPage)
                    break;
                cancellationToken.ThrowIfCancellationRequested();
                groups++;
                last = time;
            }

            next.Output.Add(next.Candidates[next.Index]);
            next.Index++;
            if (next.Index < next.Candidates.Count)
                queue.Enqueue(next, next.Candidates[next.Index].Timestamp);
        }

        if (last is not { } end)
            return (null, null);
        return (new(inputs), groups == MaxTimestampsPerPage && end < DateTimeOffset.MaxValue ? end.AddTicks(1) : null);
    }

    private static Task<List<Point>?> ReadCandidatesAsync(SeriesSession session, Guid id,
        DateTimeOffset? from, DateTimeOffset? to, CancellationToken cancellationToken) =>
        SeriesReader.ReadConsistentAsync(session, id, async revision =>
        {
            var candidates = new List<Point>();
            await foreach (var point in SeriesReader.ReadAsync(session, revision, from, to,
                cancellationToken, pointLimit: MaxTimestampsPerPage))
            {
                candidates.Add(point);
                if (candidates.Count == MaxTimestampsPerPage)
                    break;
            }

            return candidates;
        }, cancellationToken);
}
