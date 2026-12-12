using Npgsql;

namespace Chrono.Workbench.Persistence;

public sealed record SheetSummary(Guid Id, string Title);
public sealed record SheetColumn(Guid Id, Guid SeriesId, string Selection, Guid? PinnedVersionId = null);
public sealed record SheetDefinition(Guid Id, string Title, SheetColumn[] Columns);
public sealed record SavedSheet(SheetDefinition Definition, long Revision);

public static class SheetStore
{
    public static async Task<List<SheetSummary>> ListAsync(NpgsqlDataSource database, CancellationToken token)
    {
        await using var query = database.CreateCommand("SELECT id, title FROM calculation_sheet ORDER BY title, id");
        await using var reader = await query.ExecuteReaderAsync(token);
        var sheets = new List<SheetSummary>();
        while (await reader.ReadAsync(token))
        {
            sheets.Add(new SheetSummary(reader.GetGuid(0), reader.GetString(1)));
        }

        return sheets;
    }

    public static async Task<SavedSheet?> GetAsync(NpgsqlDataSource database, Guid id, CancellationToken token)
    {
        await using var query = database.CreateCommand("""
            SELECT s.title, s.revision, c.id, c.series_id, c.selection, c.pinned_version_id
            FROM calculation_sheet s
            LEFT JOIN sheet_column c ON c.sheet_id = s.id
            WHERE s.id = @id
            ORDER BY c.position
            """);
        query.Parameters.AddWithValue("id", id);
        await using var reader = await query.ExecuteReaderAsync(token);
        if (!await reader.ReadAsync(token))
        {
            return null;
        }

        string title = reader.GetString(0);
        long revision = reader.GetInt64(1);
        var columns = new List<SheetColumn>();
        do
        {
            if (!reader.IsDBNull(2))
            {
                columns.Add(new SheetColumn(reader.GetGuid(2), reader.GetGuid(3), reader.GetString(4),
                    reader.IsDBNull(5) ? null : reader.GetGuid(5)));
            }
        }
        while (await reader.ReadAsync(token));

        return new SavedSheet(new SheetDefinition(id, title, columns.ToArray()), revision);
    }

    public static async Task<bool> ReplaceAsync(
        NpgsqlDataSource database, SheetDefinition sheet, long expectedRevision, CancellationToken token)
    {
        await using var connection = await database.OpenConnectionAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await using var update = new NpgsqlCommand("""
            UPDATE calculation_sheet SET title = @title, revision = revision + 1
            WHERE id = @sheet AND revision = @revision
            """, connection, transaction);
        update.Parameters.AddWithValue("sheet", sheet.Id);
        update.Parameters.AddWithValue("title", sheet.Title);
        update.Parameters.AddWithValue("revision", expectedRevision);
        if (await update.ExecuteNonQueryAsync(token) == 0)
        {
            return false;
        }

        await using var replace = new NpgsqlCommand("""
            DELETE FROM sheet_column WHERE sheet_id = @sheet;
            INSERT INTO sheet_column (id, sheet_id, position, series_id, selection, pinned_version_id)
            SELECT id, @sheet, position - 1, series_id, selection, pinned_version_id
            FROM unnest(@ids, @series, @selections, @pins) WITH ORDINALITY
                AS c(id, series_id, selection, pinned_version_id, position)
            """, connection, transaction);
        replace.Parameters.AddWithValue("sheet", sheet.Id);
        replace.Parameters.AddWithValue("ids", sheet.Columns.Select(c => c.Id).ToArray());
        replace.Parameters.AddWithValue("series", sheet.Columns.Select(c => c.SeriesId).ToArray());
        replace.Parameters.AddWithValue("selections", sheet.Columns.Select(c => c.Selection).ToArray());
        replace.Parameters.AddWithValue("pins", sheet.Columns.Select(c => c.PinnedVersionId).ToArray());
        await replace.ExecuteNonQueryAsync(token);
        await transaction.CommitAsync(token);
        return true;
    }
}
