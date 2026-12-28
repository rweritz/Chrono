using Npgsql;
using NpgsqlTypes;

namespace Chrono.Workbench.Persistence;

public sealed record FormulaDefinition(Guid SeriesId, Guid DesiredFormulaRevisionId, string Expression,
    string Period, string Alignment, string MissingValuePolicy, int LanguageVersion);

public sealed record VersionPosition(int RevisionNumber);
public sealed record VersionSummary(Guid VersionId, int RevisionNumber, string Operation,
    long PointCount, DateTime MinAt, DateTime MaxAt);

public sealed record VersionOrigin(Guid SeriesId, Guid VersionId, int RevisionNumber, string Operation,
    long PointCount, DateTime MinAt, DateTime MaxAt, string PayloadHash, Guid? FormulaRevisionId,
    int? EvaluatorVersion, string? Expression, string? MissingValuePolicy, int? LanguageVersion,
    List<FormulaInputVersion> Inputs, Guid? PredecessorId, Guid? RestoredFromVersionId,
    string DisplayName, string FormulaName);

public static class SeriesHistory
{
    public static async Task<List<VersionSummary>?> ListAsync(
        NpgsqlDataSource database, Guid id, VersionPosition? before, int take, CancellationToken token)
    {
        // The left join distinguishes a pending identity with no publications
        // from an unknown identity. New publications sort ahead of this cursor.
        await using var query = database.CreateCommand("""
            SELECT v.id, v.revision_number, v.operation, v.point_count, v.min_at, v.max_at
            FROM time_series s
            LEFT JOIN time_series_version v ON v.series_id = s.id
                AND (@before IS NULL OR v.revision_number < @before)
            WHERE s.id = @id
            ORDER BY v.revision_number DESC
            LIMIT @take
            """);
        query.Parameters.AddWithValue("id", id);
        query.Parameters.AddWithValue("before", NpgsqlDbType.Integer, (object?)before?.RevisionNumber ?? DBNull.Value);
        query.Parameters.AddWithValue("take", take);
        await using var reader = await query.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token))
            return null;

        var versions = new List<VersionSummary>();
        do
        {
            if (!reader.IsDBNull(0))
                versions.Add(new VersionSummary(reader.GetGuid(0), reader.GetInt32(1), reader.GetString(2),
                    reader.GetInt64(3), reader.GetDateTime(4), reader.GetDateTime(5)));
        }
        while (await reader.ReadAsync(token));
        return versions;
    }

    public static async Task<FormulaDefinition?> GetDefinitionAsync(
        NpgsqlDataSource database, Guid id, CancellationToken token)
    {
        await using var query = database.CreateCommand("""
            SELECT f.id, readable_expression(f.id, f.expression), s.period, s.alignment, f.missing_value_policy, f.language_version
            FROM time_series s JOIN formula_revision f ON f.id = s.desired_formula_revision_id
            WHERE s.id = $1
            """);
        query.Parameters.AddWithValue(id);
        await using var reader = await query.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token))
            return null;
        return new FormulaDefinition(id, reader.GetGuid(0), reader.GetString(1),
            reader.GetString(2), reader.GetString(3), reader.GetString(4), reader.GetInt32(5));
    }

    // Only the version's own revision and direct edges describe its origin.
    // The series may already have a different desired definition and inputs.
    public static async Task<VersionOrigin?> GetOriginAsync(
        NpgsqlDataSource database, Guid id, Guid versionId, CancellationToken token)
    {
        await using var query = database.CreateCommand("""
            SELECT v.revision_number, v.operation, v.point_count, v.min_at, v.max_at, encode(v.payload_hash, 'hex'),
                   v.formula_revision_id, v.evaluator_version, readable_expression(f.id, f.expression), f.missing_value_policy, f.language_version,
                   d.input_series_id, d.input_version_id, i.formula_name,
                   v.predecessor_id, v.restored_from_version_id, s.display_name, s.formula_name
            FROM time_series_version v
            JOIN time_series s ON s.id = v.series_id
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
            reader.IsDBNull(10) ? null : reader.GetInt32(10), [],
            reader.IsDBNull(14) ? null : reader.GetGuid(14), reader.IsDBNull(15) ? null : reader.GetGuid(15),
            reader.GetString(16), reader.GetString(17));
        do
        {
            if (!reader.IsDBNull(11))
                origin.Inputs.Add(new FormulaInputVersion(reader.GetGuid(11), reader.GetGuid(12), reader.GetString(13)));
        }
        while (await reader.ReadAsync(token));
        return origin;
    }
}
