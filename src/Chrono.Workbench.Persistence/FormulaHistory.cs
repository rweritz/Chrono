using Npgsql;

namespace Chrono.Workbench.Persistence;

public sealed record FormulaDefinition(Guid SeriesId, Guid DesiredFormulaRevisionId, string Expression,
    string Unit, string Period, string Alignment, string MissingValuePolicy, int LanguageVersion);

public sealed record VersionOrigin(Guid SeriesId, Guid VersionId, int RevisionNumber, string Operation,
    long PointCount, DateTime MinAt, DateTime MaxAt, string PayloadHash, Guid? FormulaRevisionId,
    int? EvaluatorVersion, string? Expression, string? MissingValuePolicy, int? LanguageVersion,
    List<FormulaInputVersion> Inputs);

public static class FormulaHistory
{
    public static async Task<FormulaDefinition?> GetDefinitionAsync(
        NpgsqlDataSource database, Guid id, CancellationToken token)
    {
        await using var query = database.CreateCommand("""
            SELECT f.id, f.expression, s.unit, s.period, s.alignment, f.missing_value_policy, f.language_version
            FROM time_series s JOIN formula_revision f ON f.id = s.desired_formula_revision_id
            WHERE s.id = $1
            """);
        query.Parameters.AddWithValue(id);
        await using var reader = await query.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token))
            return null;
        return new FormulaDefinition(id, reader.GetGuid(0), reader.GetString(1), reader.GetString(2),
            reader.GetString(3), reader.GetString(4), reader.GetString(5), reader.GetInt32(6));
    }

    // Only the version's own revision and direct edges describe its origin.
    // The series may already have a different desired definition and inputs.
    public static async Task<VersionOrigin?> GetOriginAsync(
        NpgsqlDataSource database, Guid id, Guid versionId, CancellationToken token)
    {
        await using var query = database.CreateCommand("""
            SELECT v.revision_number, v.operation, v.point_count, v.min_at, v.max_at, encode(v.payload_hash, 'hex'),
                   v.formula_revision_id, v.evaluator_version, f.expression, f.missing_value_policy, f.language_version,
                   d.input_series_id, d.input_version_id, i.formula_name
            FROM time_series_version v
            LEFT JOIN formula_revision f ON f.id = v.formula_revision_id
            LEFT JOIN version_dependency d ON d.version_id = v.id
            LEFT JOIN time_series i ON i.id = d.input_series_id
            WHERE v.series_id = $1 AND v.id = $2
            ORDER BY d.input_series_id
            """);
        query.Parameters.AddWithValue(id);
        query.Parameters.AddWithValue(versionId);
        await using var reader = await query.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token))
            return null;

        var origin = new VersionOrigin(id, versionId, reader.GetInt32(0), reader.GetString(1),
            reader.GetInt64(2), reader.GetDateTime(3), reader.GetDateTime(4), reader.GetString(5),
            reader.IsDBNull(6) ? null : reader.GetGuid(6), reader.IsDBNull(7) ? null : reader.GetInt32(7),
            reader.IsDBNull(8) ? null : reader.GetString(8), reader.IsDBNull(9) ? null : reader.GetString(9),
            reader.IsDBNull(10) ? null : reader.GetInt32(10), []);
        do
        {
            if (!reader.IsDBNull(11))
                origin.Inputs.Add(new FormulaInputVersion(reader.GetGuid(11), reader.GetGuid(12), reader.GetString(13)));
        }
        while (await reader.ReadAsync(token));
        return origin;
    }
}
