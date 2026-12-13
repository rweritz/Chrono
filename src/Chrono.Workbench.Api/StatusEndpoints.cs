using Chrono.Workbench.Persistence;
using Npgsql;
using static Chrono.Workbench.Api.ApiResults;

namespace Chrono.Workbench.Api;

internal static class StatusEndpoints
{
    public static void MapStatuses(this RouteGroupBuilder group)
    {
        group.MapGet("/series/{id:guid}/status", async (Guid id, NpgsqlDataSource database, CancellationToken token) =>
            (await new CalculationStatuses(database).ReadAsync([id], token)).SingleOrDefault() is { } status
                ? Results.Ok(status)
                : Problem(404, "series_not_found", "This series does not exist."));
        group.MapGet("/series/statuses", BatchAsync);
        group.MapPost("/series/{id:guid}/recalculation", RetryAsync);
    }

    private static async Task<IResult> BatchAsync(string? ids, NpgsqlDataSource database, CancellationToken token)
    {
        string[] entries = ids?.Split(',') ?? [];
        if (entries.Length is < 1 or > 100 || entries.Any(entry => !Guid.TryParse(entry, out _)))
            return Problem(400, "invalid_ids", "Supply between 1 and 100 comma-separated series IDs.");

        return Results.Ok(await new CalculationStatuses(database).ReadAsync(entries.Select(Guid.Parse).ToArray(), token));
    }

    private static async Task<IResult> RetryAsync(Guid id, Guid? attemptId, NpgsqlDataSource database,
        ILoggerFactory logs, CancellationToken token)
    {
        var (accepted, status) = await new CalculationStatuses(database).RetryAsync(id, attemptId, token);
        if (status is null)
            return MissingSeries();
        if (!accepted)
            return Problem(409, "retry_unavailable", "Only the latest failed calculation can be retried. Refresh its status.");

        logs.CreateLogger(nameof(StatusEndpoints)).LogInformation(
            "Manual retry queued for attempt {AttemptId} series {SeriesId} revision {RevisionId}",
            status.AttemptId, id, status.DesiredFormulaRevisionId);
        return Results.Accepted($"/api/v1/series/{id}/status", status);
    }
}
