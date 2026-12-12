using Npgsql;
using NpgsqlTypes;

namespace Chrono.Workbench.Persistence;

public sealed record SeriesSummary(
    Guid Id, string DisplayName, string FormulaName, string Kind, string Unit,
    string Period, string Alignment, bool Archived, Guid? CurrentVersionId,
    Guid? DesiredFormulaRevisionId, string? Freshness);

public sealed record SeriesPosition(string DisplayName, Guid Id);

public static class SeriesLibrary
{
    public static async Task<List<SeriesSummary>> SearchAsync(
        NpgsqlDataSource database, string search, bool includeArchived,
        SeriesPosition? after, int take, CancellationToken token)
    {
        await using var query = database.CreateCommand("""
            SELECT id, display_name, formula_name, kind, unit, period, alignment, archived, current_version_id,
                   desired_formula_revision_id, c.freshness
            FROM time_series s LEFT JOIN calculation_state c ON c.series_id = s.id
            WHERE (@includeArchived OR NOT archived)
              AND (strpos(lower(display_name), lower(@search)) > 0 OR strpos(lower(formula_name), lower(@search)) > 0)
              AND (@name IS NULL OR (lower(display_name), id) > (lower(@name), @id))
            ORDER BY lower(display_name), id
            LIMIT @take
            """);
        query.Parameters.AddWithValue("includeArchived", includeArchived);
        query.Parameters.AddWithValue("search", search);
        query.Parameters.AddWithValue("name", NpgsqlDbType.Text, (object?)after?.DisplayName ?? DBNull.Value);
        query.Parameters.AddWithValue("id", after?.Id ?? Guid.Empty);
        query.Parameters.AddWithValue("take", take);
        await using var reader = await query.ExecuteReaderAsync(token);
        var results = new List<SeriesSummary>();
        while (await reader.ReadAsync(token))
        {
            results.Add(new SeriesSummary(
                reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
                reader.GetString(4), reader.GetString(5), reader.GetString(6), reader.GetBoolean(7),
                reader.IsDBNull(8) ? null : reader.GetGuid(8),
                reader.IsDBNull(9) ? null : reader.GetGuid(9), reader.IsDBNull(10) ? null : reader.GetString(10)));
        }

        return results;
    }
}
