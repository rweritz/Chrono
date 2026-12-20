using Chrono.TimeSeries;
using Chrono.TimeSeries.Formulas;
using Chrono.TimeSeries.Named;
using System.Runtime.CompilerServices;
using Npgsql;
using NpgsqlTypes;

namespace Chrono.Workbench.Persistence;

// A calculation reads exactly the immutable versions chosen by its preview or worker claim.
public sealed class FormulaData(NpgsqlDataSource database, IReadOnlyDictionary<Guid, Guid> versions,
    int? inputLimit = null) : ISeriesDataSource<double>
{
    internal static MissingValuePolicy ParsePolicy(string policy) => policy switch
    {
        "Intersection" => MissingValuePolicy.Intersection,
        "UnionWithZero" => MissingValuePolicy.UnionWithZero,
        "Throw" => MissingValuePolicy.Throw,
        _ => throw new FormulaException(new("Select Intersection, UnionWithZero or Throw.", 0, 0))
    };

    public async IAsyncEnumerable<SeriesBatch<double>> ReadAsync(IReadOnlyCollection<Guid> seriesIds,
        DateTimeOffset? from, DateTimeOffset? to, [EnumeratorCancellation] CancellationToken token)
    {
        if (seriesIds.Count == 0)
            yield break;

        var ids = seriesIds.ToArray();
        var versionIds = ids.Select(id => versions[id]).ToArray();
        int? remaining = inputLimit;
        // A timestamp must be wholly in one page even if many series overlap there.
        const int pageSize = 4096;
        DateTime? after = null;
        while (true)
        {
            await using var query = database.CreateCommand("""
                SELECT p.observed_at, array_agg(v.series_id), array_agg(p.value)
                FROM unnest($1::uuid[], $2::uuid[]) AS b(series_id, version_id)
                JOIN time_series_version v ON (v.series_id, v.id) = (b.series_id, b.version_id)
                CROSS JOIN LATERAL (
                    SELECT observed_at, value FROM time_series_point
                    WHERE point_payload_id = v.point_payload_id
                      AND observed_at >= coalesce($3, '-infinity')
                      AND observed_at < coalesce($4, 'infinity')
                      AND observed_at > coalesce($5, '-infinity')
                    ORDER BY observed_at LIMIT $6
                ) p
                GROUP BY p.observed_at ORDER BY p.observed_at LIMIT $6
                """);
            query.Parameters.AddWithValue(ids);
            query.Parameters.AddWithValue(versionIds);
            query.Parameters.AddWithValue(NpgsqlDbType.TimestampTz, (object?)from?.UtcDateTime ?? DBNull.Value);
            query.Parameters.AddWithValue(NpgsqlDbType.TimestampTz, (object?)to?.UtcDateTime ?? DBNull.Value);
            query.Parameters.AddWithValue(NpgsqlDbType.TimestampTz, (object?)after ?? DBNull.Value);
            query.Parameters.AddWithValue(pageSize);

            var inputs = ids.ToDictionary(id => id, _ => new List<TimeSeriesPoint<double>>());
            int count = 0;
            await using (var reader = await query.ExecuteReaderAsync(token))
            {
                while (await reader.ReadAsync(token))
                {
                    var at = reader.GetDateTime(0);
                    var rowIds = reader.GetFieldValue<Guid[]>(1);
                    // A disjoint Intersection may never reach the preview output limit.
                    // Enforce its separate input budget before buffering the row.
                    if (remaining.HasValue && (remaining -= rowIds.Length) < 0)
                        throw new FormulaException(new("Too many input points for a preview. Select a smaller window.", 0, 0));
                    var values = reader.GetFieldValue<double[]>(2);
                    for (int i = 0; i < rowIds.Length; i++)
                        inputs[rowIds[i]].Add(new(at, values[i]));
                    after = at;
                    count++;
                }
            }

            if (count != 0)
                yield return new SeriesBatch<double>(inputs.ToDictionary(pair => pair.Key, pair => pair.Value.AsEnumerable()));
            if (count < pageSize)
                yield break;
        }
    }
}
