using Chrono.Workbench.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Npgsql;

namespace Chrono.Workbench.Api;

internal static class SheetEndpoints
{
    private const int MaxColumns = 100;
    private const int MaxPageSize = 500;

    public static void MapSheets(this RouteGroupBuilder group)
    {
        group.MapGet("/series", SearchAsync);
        group.MapGet("/sheets", (NpgsqlDataSource database, CancellationToken token) => SheetStore.ListAsync(database, token));
        group.MapGet("/sheets/{id:guid}", GetAsync);
        group.MapPut("/sheets/{id:guid}", ReplaceAsync);
        group.MapGet("/sheets/{id:guid}/window", WindowAsync);
    }

    private static async Task<IResult> SearchAsync(
        string? search, string? includeArchived, string? limit, string? cursor,
        NpgsqlDataSource database, IDataProtectionProvider protection, CancellationToken token)
    {
        if (!TryPageSize(limit, 50, out int size))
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
            || sheet.Columns.Any(c => c is null || c.Id == Guid.Empty || c.SeriesId == Guid.Empty || c.Selection != "FollowCurrent")
            || sheet.Columns.DistinctBy(c => c.Id).Count() != sheet.Columns.Length)
        {
            return Problem(422, "invalid_columns",
                $"Use at most {MaxColumns} FollowCurrent columns, each with a unique column ID and a series ID.");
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
            return Problem(422, "invalid_columns", "Check that series exist and column IDs belong to this sheet.");
        }

        context.Response.Headers.ETag = ETag(id, current.Revision + 1);
        return Results.Ok(sheet);
    }

    private static async Task<IResult> WindowAsync(
        Guid id, string? from, string? to, string? limit, string? cursor,
        NpgsqlDataSource database, IDataProtectionProvider protection, CancellationToken token)
    {
        if (!TryPageSize(limit, 200, out int size))
        {
            return InvalidLimit();
        }

        if (!TryBound(from, out DateTimeOffset? start) || !TryBound(to, out DateTimeOffset? stop) || start >= stop)
        {
            return Problem(400, "invalid_window",
                "Use ISO 8601 instants with explicit offsets and microsecond precision. The start must precede the end.");
        }

        var pages = new PageCursor(protection.CreateProtector("window.v1", $"{id:D}/{start:O}/{stop:O}"));
        IResult? error = pages.Decode(cursor, out WindowPosition? position);
        if (error is not null)
        {
            return error;
        }

        SheetWindow? window = await SheetWindow.ReadAsync(database, id, start, stop, position, size + 1, token);
        if (window is null)
        {
            return MissingSheet();
        }

        string? nextCursor = null;
        if (window.Rows.Count > size)
        {
            window.Rows.RemoveAt(size);
            ColumnVersion[] selected = window.Columns.Select(c => new ColumnVersion(c.Id, c.SeriesId, c.ResolvedVersionId)).ToArray();
            nextCursor = pages.Encode(new WindowPosition(window.Rows[^1].At, selected));
        }

        return Results.Ok(new { window.Columns, window.Rows, nextCursor });
    }

    private static bool TryPageSize(string? limit, int defaultSize, out int size)
    {
        size = defaultSize;
        if (limit is not null && (!int.TryParse(limit, out size) || size <= 0))
        {
            return false;
        }

        size = Math.Min(size, MaxPageSize);
        return true;
    }

    private static bool TryBound(string? text, out DateTimeOffset? bound)
    {
        bound = null;
        if (text is null)
        {
            return true;
        }

        bool valid = WorkbenchTimestamp.TryParse(text, out DateTimeOffset instant);
        bound = instant;
        return valid;
    }

    private static string ETag(Guid id, long revision) => $"\"{id:N}.{revision}\"";

    private static IResult InvalidLimit() => Problem(400, "invalid_limit", "Use a positive integer for limit.");

    private static IResult MissingSheet() => Problem(404, "sheet_not_found", "This sheet does not exist.");

    private static IResult Problem(int status, string code, string detail) =>
        Results.Problem(statusCode: status, detail: detail, extensions: new Dictionary<string, object?> { ["code"] = code });
}
