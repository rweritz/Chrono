using Chrono.Workbench.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Npgsql;
using static Chrono.Workbench.Api.ApiResults;

namespace Chrono.Workbench.Api;

internal static class HistoryEndpoints
{
    public static void MapHistory(this RouteGroupBuilder group)
    {
        group.MapGet("/series/{id:guid}", GetAsync);
        group.MapGet("/series/{id:guid}/versions", ListAsync);
        group.MapGet("/series/{id:guid}/versions/{versionId:guid}", GetOriginAsync);
        group.MapGet("/series/{id:guid}/window", WindowEndpoints.SeriesAsync);
    }

    private static async Task<IResult> GetAsync(Guid id, NpgsqlDataSource database, CancellationToken token)
    {
        var series = await SeriesLibrary.GetAsync(database, id, token);
        return series is null ? MissingSeries() : Results.Ok(series);
    }

    private static async Task<IResult> ListAsync(Guid id, string? limit, string? cursor,
        NpgsqlDataSource database, IDataProtectionProvider protection, CancellationToken token)
    {
        if (!PageCursor.TryPageSize(limit, 50, out int size))
            return InvalidLimit();

        var pages = new PageCursor(protection.CreateProtector("versions.v1", id.ToString("D")));
        IResult? error = pages.Decode(cursor, out VersionPosition? before);
        if (error is not null)
            return error;

        var items = await SeriesHistory.ListAsync(database, id, before, size + 1, token);
        if (items is null)
            return MissingSeries();

        string? nextCursor = null;
        if (items.Count > size)
        {
            items.RemoveAt(size);
            nextCursor = pages.Encode(new VersionPosition(items[^1].RevisionNumber));
        }

        return Results.Ok(new { items, nextCursor });
    }

    private static async Task<IResult> GetOriginAsync(Guid id, Guid versionId,
        NpgsqlDataSource database, CancellationToken token)
    {
        var origin = await SeriesHistory.GetOriginAsync(database, id, versionId, token);
        return origin is null ? MissingVersion() : Results.Ok(origin);
    }
}
