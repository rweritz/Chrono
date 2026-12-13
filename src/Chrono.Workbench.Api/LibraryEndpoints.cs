using Chrono.Workbench.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Npgsql;
using static Chrono.Workbench.Api.ApiResults;

namespace Chrono.Workbench.Api;

internal static class LibraryEndpoints
{
    private sealed record RenameRequest(string? DisplayName);

    public static void MapLibrary(this RouteGroupBuilder group)
    {
        group.MapGet("/series", SearchAsync);
        group.MapPut("/series/{id:guid}/display-name", RenameAsync);
        group.MapPost("/series/{id:guid}/archive", ArchiveAsync);
    }

    private static async Task<IResult> RenameAsync(
        Guid id, RenameRequest request, NpgsqlDataSource database, CancellationToken token)
    {
        string name = request.DisplayName?.Trim() ?? "";
        if (name.Length is 0 or > 200 || name.Contains('\0'))
            return Problem(422, "invalid_display_name", "Supply a display name of 1 to 200 characters.");

        return EditResult(await SeriesLibrary.RenameAsync(database, id, name, token));
    }

    private static async Task<IResult> ArchiveAsync(Guid id, NpgsqlDataSource database, CancellationToken token) =>
        EditResult(await SeriesLibrary.ArchiveAsync(database, id, token));

    private static IResult EditResult((SeriesEditOutcome Outcome, SeriesSummary? Series) result) =>
        result.Outcome switch
        {
            SeriesEditOutcome.Missing => MissingSeries(),
            SeriesEditOutcome.Archived => Problem(409, "archived_series", "Archived series cannot be renamed."),
            SeriesEditOutcome.NameConflict => Problem(409, "name_conflict", "This series name is already in use."),
            _ => Results.Ok(result.Series)
        };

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
}
