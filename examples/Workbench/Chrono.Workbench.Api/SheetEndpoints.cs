using Chrono.Workbench.Persistence;
using Npgsql;
using static Chrono.Workbench.Api.ApiResults;

namespace Chrono.Workbench.Api;

internal static class SheetEndpoints
{
    private const int MaxColumns = 100;
    private sealed record CreateSheet(string? Title);

    public static void MapSheets(this RouteGroupBuilder group)
    {
        group.MapGet("/sheets", (NpgsqlDataSource database, CancellationToken token) => SheetStore.ListAsync(database, token));
        group.MapPost("/sheets", CreateAsync);
        group.MapGet("/sheets/{id:guid}", GetAsync);
        group.MapPut("/sheets/{id:guid}", ReplaceAsync);
        group.MapDelete("/sheets/{id:guid}", DeleteAsync);
        group.MapGet("/sheets/{id:guid}/window", WindowEndpoints.SheetAsync);
    }

    private static async Task<IResult> CreateAsync(
        CreateSheet request, HttpResponse response, NpgsqlDataSource database, CancellationToken token)
    {
        string title = request.Title?.Trim() ?? "";
        if (!ValidTitle(title))
            return InvalidSheet();

        SavedSheet? sheet = await SheetStore.CreateAsync(database, title, token);
        if (sheet is null)
            return NameConflict();
        Guid id = sheet.Definition.Id;
        response.Headers.ETag = ETag(id, sheet.Revision);
        return Results.Created($"/api/v1/sheets/{id}", sheet.Definition);
    }

    private static async Task<IResult> GetAsync(
        Guid id, HttpResponse response, NpgsqlDataSource database, CancellationToken token)
    {
        SavedSheet? sheet = await SheetStore.GetAsync(database, id, token);
        if (sheet is null)
        {
            return MissingSheet();
        }

        response.Headers.ETag = ETag(id, sheet.Revision);
        return Results.Ok(sheet.Definition);
    }

    private static async Task<IResult> ReplaceAsync(
        Guid id, SheetDefinition sheet, HttpContext context, NpgsqlDataSource database, CancellationToken token)
    {
        string title = sheet.Title?.Trim() ?? "";
        if (sheet.Id != id || !ValidTitle(title))
            return InvalidSheet();
        sheet = sheet with { Title = title };

        if (sheet.Columns is null || sheet.Columns.Length > MaxColumns
            || sheet.Columns.Any(c => c is null || c.Id == Guid.Empty || c.SeriesId == Guid.Empty
                || !(c is { Selection: "FollowCurrent", PinnedVersionId: null }
                    or { Selection: "Pinned", PinnedVersionId: not null }))
            || sheet.Columns.DistinctBy(c => c.Id).Count() != sheet.Columns.Length)
        {
            return Problem(422, "invalid_columns",
                $"Use at most {MaxColumns} unique column IDs. Supply a series and either FollowCurrent or Pinned with a version ID.");
        }

        var (current, error) = await CheckMatchAsync(id, context.Request, database, token);
        if (current is null)
            return error!;
        var identities = current.Definition.Columns.ToDictionary(column => column.Id, column => column.SeriesId);
        if (sheet.Columns.Any(c => identities.TryGetValue(c.Id, out var series) && series != c.SeriesId))
            return Problem(422, "invalid_columns", "Use a new column ID when adding a different series.");

        try
        {
            if (!await SheetStore.ReplaceAsync(database, sheet, current.Revision, token))
                return StaleSheet();
        }
        catch (PostgresException ex) when (ex.ConstraintName == "unique_sheet_title")
        {
            return NameConflict();
        }
        catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.ForeignKeyViolation or PostgresErrorCodes.UniqueViolation)
        {
            return Problem(422, "invalid_columns", "Check the series IDs, ownership of pinned versions and uniqueness of column IDs.");
        }

        context.Response.Headers.ETag = ETag(id, current.Revision + 1);
        return Results.Ok(sheet);
    }

    private static async Task<IResult> DeleteAsync(
        Guid id, HttpRequest request, NpgsqlDataSource database, CancellationToken token)
    {
        var (current, error) = await CheckMatchAsync(id, request, database, token);
        if (current is null)
            return error!;
        return await SheetStore.DeleteAsync(database, id, current.Revision, token) ? Results.NoContent() : StaleSheet();
    }

    private static async Task<(SavedSheet? Sheet, IResult? Error)> CheckMatchAsync(
        Guid id, HttpRequest request, NpgsqlDataSource database, CancellationToken token)
    {
        if (request.Headers.IfMatch.Count == 0)
            return (null, Problem(428, "missing_if_match", "Include the saved sheet's ETag in If-Match."));
        SavedSheet? current = await SheetStore.GetAsync(database, id, token);
        if (current is null)
            return (null, MissingSheet());
        return request.Headers.IfMatch == ETag(id, current.Revision) ? (current, null) : (null, StaleSheet());
    }

    private static bool ValidTitle(string title) => title.Length is > 0 and <= 200 && !title.Contains('\0');

    private static IResult InvalidSheet() =>
        Problem(422, "invalid_sheet", "Use a title of 1 to 200 characters and keep the same sheet ID when editing.");

    private static IResult NameConflict() => Problem(409, "name_conflict", "This sheet title is already in use.");

    private static IResult StaleSheet() =>
        Problem(412, "stale_sheet", "This sheet has changed. Reload it before editing.");

    private static string ETag(Guid id, long revision) => $"\"{id:N}.{revision}\"";
}
