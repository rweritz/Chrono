using Npgsql;
using static Chrono.Workbench.Api.ApiResults;

namespace Chrono.Workbench.Api;

internal static class StatusEndpoints
{
    public static void MapStatuses(this RouteGroupBuilder group)
    {
        group.MapGet("/series/{id:guid}/status", async (Guid id, NpgsqlDataSource database, CancellationToken token) =>
            (await ReadAsync(database, [id], token)).SingleOrDefault() is { } status
                ? Results.Ok(status)
                : Problem(404, "series_not_found", "This series does not exist."));
        group.MapGet("/series/statuses", BatchAsync);
    }

    private static async Task<IResult> BatchAsync(string? ids, NpgsqlDataSource database, CancellationToken token)
    {
        string[] entries = ids?.Split(',') ?? [];
        if (entries.Length is < 1 or > 100 || entries.Any(entry => !Guid.TryParse(entry, out _)))
            return Problem(400, "invalid_ids", "Supply between 1 and 100 comma-separated series IDs.");

        return Results.Ok(await ReadAsync(database, entries.Select(Guid.Parse).ToArray(), token));
    }

    private sealed record Status(Guid SeriesId, Guid? DesiredFormulaRevisionId, Guid? CurrentVersionId,
        string? Freshness, string? Detail, Guid? AttemptId);

    private static async Task<List<Status>> ReadAsync(NpgsqlDataSource database, Guid[] ids, CancellationToken token)
    {
        await using var query = database.CreateCommand("""
            SELECT s.id, s.desired_formula_revision_id, s.current_version_id, c.freshness, c.detail, c.attempt_id
            FROM time_series s LEFT JOIN calculation_state c ON c.series_id = s.id
            WHERE s.id = ANY($1)
            """);
        query.Parameters.AddWithValue(ids);
        await using var reader = await query.ExecuteReaderAsync(token);
        var statuses = new List<Status>();
        while (await reader.ReadAsync(token))
        {
            statuses.Add(new Status(reader.GetGuid(0), reader.IsDBNull(1) ? null : reader.GetGuid(1),
                reader.IsDBNull(2) ? null : reader.GetGuid(2), reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4), reader.IsDBNull(5) ? null : reader.GetGuid(5)));
        }
        return statuses;
    }
}
