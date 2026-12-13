using System.Runtime.CompilerServices;
using Npgsql;
using NpgsqlTypes;

namespace Chrono.Workbench.Persistence;

public static class FormulaData
{
    internal static async IAsyncEnumerable<FormulaPoint> EvaluateAsync(NpgsqlDataSource database,
        IReadOnlyDictionary<Guid, Guid> versions, string canonicalJson, string policy,
        [EnumeratorCancellation] CancellationToken token, DateTime? from = null, DateTime? to = null,
        int? inputLimit = null)
    {
        var evaluator = FormulaEngine.Start(canonicalJson, policy);
        await foreach (var inputs in ReadBatchesAsync(database, versions, from, to, token, inputLimit))
        {
            foreach (var point in evaluator.Run(inputs, token))
                yield return point;
        }
        token.ThrowIfCancellationRequested();
        if (evaluator.Finish() is { } last)
            yield return last;
    }

    // Page immutable inputs together. A timestamp must be wholly in one batch
    // even if many series overlap there or one of them is much denser.
    public static async IAsyncEnumerable<Dictionary<Guid, IEnumerable<FormulaPoint>>> ReadBatchesAsync(
        NpgsqlDataSource database, IReadOnlyDictionary<Guid, Guid> versions, DateTime? from, DateTime? to,
        [EnumeratorCancellation] CancellationToken token, int? inputLimit = null)
    {
        if (versions.Count == 0)
            yield break;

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
            query.Parameters.AddWithValue(versions.Keys.ToArray());
            query.Parameters.AddWithValue(versions.Values.ToArray());
            query.Parameters.AddWithValue(NpgsqlDbType.TimestampTz, (object?)from ?? DBNull.Value);
            query.Parameters.AddWithValue(NpgsqlDbType.TimestampTz, (object?)to ?? DBNull.Value);
            query.Parameters.AddWithValue(NpgsqlDbType.TimestampTz, (object?)after ?? DBNull.Value);
            query.Parameters.AddWithValue(pageSize);

            var inputs = versions.Keys.ToDictionary(id => id, _ => new List<FormulaPoint>());
            int count = 0;
            await using (var reader = await query.ExecuteReaderAsync(token))
            {
                while (await reader.ReadAsync(token))
                {
                    var at = reader.GetDateTime(0);
                    var ids = reader.GetFieldValue<Guid[]>(1);
                    // A disjoint Intersection may never reach the preview output limit.
                    // Enforce its separate input budget before buffering the row.
                    if (inputLimit.HasValue && (inputLimit -= ids.Length) < 0)
                        throw new FormulaException(new("Too many input points for a preview. Select a smaller window.", 0, 0));
                    var values = reader.GetFieldValue<double[]>(2);
                    for (int i = 0; i < ids.Length; i++)
                        inputs[ids[i]].Add(new FormulaPoint(at, values[i]));
                    after = at;
                    count++;
                }
            }

            if (count != 0)
                yield return inputs.ToDictionary(pair => pair.Key, pair => pair.Value.AsEnumerable());
            if (count < pageSize)
                yield break;
        }
    }
}
