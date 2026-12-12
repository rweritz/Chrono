using Chrono.Workbench.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Npgsql;
using static Chrono.Workbench.Api.ApiResults;

namespace Chrono.Workbench.Api;

internal static class SheetEndpoints
{
    private const int MaxColumns = 100;

    public static void MapSheets(this RouteGroupBuilder group)
    {
        group.MapGet("/series", SearchAsync);
        group.MapGet("/sheets", (NpgsqlDataSource database, CancellationToken token) => SheetStore.ListAsync(database, token));
        group.MapGet("/sheets/{id:guid}", GetAsync);
        group.MapPut("/sheets/{id:guid}", ReplaceAsync);
        group.MapGet("/sheets/{id:guid}/window", WindowEndpoints.SheetAsync);
    }

    private static async Task<IResult> SearchAsync(
        string? search, string? includeArchived, string? limit, string? cursor,
        NpgsqlDataSource database, IDataProtectionProvider protection, CancellationToken token)
    {
        if (!PageCursor.TryPageSize(limit, 50, out int size))
        {
            return InvalidLimit();
        }

        if (!bool.TryParse(includeArchived ?? "false", out bool archived) || search?.Contains('\0') == true)
        {
            return Problem(400, "invalid_search", "Use true or false for includeArchived and a search without null characters.");
        }

        string term = search?.Trim() ?? "";
        var pages = new PageCursor(protection.CreateProtector("library.v1", $"{archived}/{term}"));
        IResult? error = pages.Decode(cursor, out SeriesPosition? after);
        if (error is not null)
        {
            return error;
        }

        List<SeriesSummary> items = await SeriesLibrary.SearchAsync(database, term, archived, after, size + 1, token);
        string? nextCursor = null;
        if (items.Count > size)
        {
            items.RemoveAt(size);
            nextCursor = pages.Encode(new SeriesPosition(items[^1].DisplayName, items[^1].Id));
        }

        return Results.Ok(new { items, nextCursor });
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
        if (sheet.Id != id || string.IsNullOrWhiteSpace(sheet.Title) || sheet.Title.Contains('\0'))
        {
            return Problem(422, "invalid_sheet", "Supply the sheet ID and a nonempty title without null characters.");
        }

        if (sheet.Columns is null || sheet.Columns.Length > MaxColumns
            || sheet.Columns.Any(c => c is null || c.Id == Guid.Empty || c.SeriesId == Guid.Empty
                || !(c is { Selection: "FollowCurrent", PinnedVersionId: null }
                    or { Selection: "Pinned", PinnedVersionId: not null }))
            || sheet.Columns.DistinctBy(c => c.Id).Count() != sheet.Columns.Length)
        {
            return Problem(422, "invalid_columns",
                $"Use at most {MaxColumns} unique column IDs. Supply a series and either FollowCurrent or Pinned with a version ID.");
        }

        if (context.Request.Headers.IfMatch.Count == 0)
        {
            return Problem(428, "missing_if_match", "Include the saved sheet's ETag in If-Match.");
        }

        SavedSheet? current = await SheetStore.GetAsync(database, id, token);
        if (current is null)
        {
            return MissingSheet();
        }

        try
        {
            if (context.Request.Headers.IfMatch != ETag(id, current.Revision)
                || !await SheetStore.ReplaceAsync(database, sheet, current.Revision, token))
            {
                return Problem(412, "stale_sheet", "This sheet has changed. Reload it before saving.");
            }
        }
        catch (PostgresException error) when (error.SqlState is PostgresErrorCodes.ForeignKeyViolation or PostgresErrorCodes.UniqueViolation)
        {
            return Problem(422, "invalid_columns", "Check the series IDs, ownership of pinned versions and uniqueness of column IDs.");
        }

        context.Response.Headers.ETag = ETag(id, current.Revision + 1);
        return Results.Ok(sheet);
    }

    private static string ETag(Guid id, long revision) => $"\"{id:N}.{revision}\"";
}
