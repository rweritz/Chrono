using Chrono.TimeSeries.Formulas;
using Chrono.Workbench.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Npgsql;
using static Chrono.Workbench.Api.ApiResults;

namespace Chrono.Workbench.Api;

internal static class WindowEndpoints
{
    public static Task<IResult> SheetAsync(
        Guid id, string? from, string? to, string? limit, string? cursor,
        string? rollup, string? period, NpgsqlDataSource database, IDataProtectionProvider protection,
        CancellationToken token) =>
        WindowAsync(new WindowTarget(id), from, to, limit, cursor, database, protection, token,
            rollup == null && period == null ? null : new DisplayRollup(rollup ?? "", period ?? ""));

    public static Task<IResult> SeriesAsync(
        Guid id, string? version, string? from, string? to, string? limit, string? cursor,
        NpgsqlDataSource database, IDataProtectionProvider protection, CancellationToken token)
    {
        Guid? pin = null;
        if (version is not (null or "current"))
        {
            if (!Guid.TryParse(version, out Guid versionId))
                return Task.FromResult(Problem(400, "invalid_version", "Choose current or a published version ID."));
            pin = versionId;
        }

        return WindowAsync(new WindowTarget(id, true, pin), from, to, limit, cursor, database, protection, token);
    }

    private static async Task<IResult> WindowAsync(
        WindowTarget target, string? from, string? to, string? limit, string? cursor,
        NpgsqlDataSource database, IDataProtectionProvider protection, CancellationToken token, DisplayRollup? rollup = null)
    {
        if (!PageCursor.TryPageSize(limit, 200, out int size))
        {
            return InvalidLimit();
        }

        if (!TryBound(from, out DateTimeOffset? start) || !TryBound(to, out DateTimeOffset? stop) || start >= stop)
        {
            return Problem(400, "invalid_window",
                "Use ISO 8601 instants with explicit offsets and microsecond precision. The start must precede the end.");
        }

        var scope = protection.CreateProtector("window.v2",
            $"{target.IsSeries}/{target.Id:D}/{target.PinnedVersionId:D}/{start:O}/{stop:O}");
        var pages = new PageCursor(rollup == null ? scope :
            scope.CreateProtector($"function={rollup.Function}", $"period={rollup.Period}"));
        IResult? error = pages.Decode(cursor, out WindowPosition? position);
        if (error is not null)
        {
            return error;
        }

        SheetWindow? window;
        try
        {
            window = await SheetWindow.ReadAsync(database, target, start, stop, position, size + 1, token, rollup);
        }
        catch (FormulaException invalid)
        {
            return Problem(422, "invalid_rollup", invalid.Message);
        }

        if (window is null)
        {
            if (!target.IsSeries)
                return MissingSheet();
            return target.PinnedVersionId.HasValue ? MissingVersion() : MissingSeries();
        }

        string? nextCursor = null;
        if (window.Rows.Count > size)
        {
            window.Rows.RemoveAt(size);
            ColumnVersion[] selected = window.Columns.Select(c =>
                new ColumnVersion(c.Id, c.SeriesId, c.ResolvedVersionId, c.PinnedVersionId.HasValue)).ToArray();
            nextCursor = pages.Encode(new WindowPosition(window.Rows[^1].At, selected));
        }

        return Results.Ok(new { window.Columns, window.Rows, nextCursor });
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
}
