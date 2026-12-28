using System.Diagnostics;
using Chrono.Workbench.Persistence;

internal sealed partial class Fixture
{
    private async Task<SheetWindow> ReadAsync(WindowTarget sheet, int start, int limit,
        WindowPosition? position = null, List<double>? samples = null)
    {
        var clock = Stopwatch.StartNew();
        var page = await SheetWindow.ReadAsync(database, sheet, Time(start), Time(Slots),
            position, limit, default);
        samples?.Add(clock.Elapsed.TotalMilliseconds);
        return page ?? throw new InvalidDataException("Missing sheet.");
    }

    private static WindowPosition Continue(SheetWindow page) => new(page.Rows[^1].At, page.Columns
        .Select(c => new ColumnVersion(c.Id, c.SeriesId, c.ResolvedVersionId, c.PinnedVersionId.HasValue)).ToArray());

    private async Task SampleAsync(WindowTarget sheet, int width, bool pinned)
    {
        var pageMs = new List<double>();
        for (int i = 0; i < 5; i++)
        {
            int start = i * (Slots - 200) / 4;
            var page = await ReadAsync(sheet, start, 200, samples: pageMs);
            Check(page, start, 200, width, pinned, pinned ? _initial : _current);
        }
        Report.Write("read", new { width, pinned, rows = 200, pageMs });
    }

    private async Task ScanAsync(WindowTarget sheet, bool pinned)
    {
        var pageMs = new List<double>();
        WindowPosition? position = null;
        long cells = 0;
        for (int start = 0; start < Slots; start += 500)
        {
            var page = await ReadAsync(sheet, 0, 500, position, pageMs);
            Check(page, start, Math.Min(Slots - start, 500), SeriesCount, pinned, pinned ? _initial : _current);
            cells += page.Rows.Sum(r => r.Values.Count);
            position = Continue(page);
        }
        Require(cells == Points * SeriesCount, "Incorrect scan size.");
        Report.Write("scan", new { pinned, rows = Slots, cells, ms = pageMs.Sum(), pageMs });
    }

    private void Check(SheetWindow page, int start, int count, int width, bool pinned, Guid[] versions)
    {
        Require(page.Columns.Count == width && page.Rows.Count == count, "Unexpected window dimensions.");
        for (int i = 0; i < width; i++)
        {
            var column = page.Columns[i];
            Require(column.SeriesId == _series[i] && column.ResolvedVersionId == versions[i]
                && column.PinnedVersionId.HasValue == pinned, "Window order or version changed.");
            Require(column.Period == "FiveMinutes", "Wrong period.");
        }

        for (int j = 0; j < count; j++)
        {
            int slot = start + j;
            var row = page.Rows[j];
            Require(row.At == Time(slot), "Missing, reordered or duplicate timestamp.");
            int present = 0;
            for (int i = 0; i < width; i++)
            {
                int source = i < SourceCount ? i : i % 2;
                int increment = i < SourceCount ? 0 : (i - SourceCount) / 2 + 1;
                bool replaced = versions[i] != _initial[i];
                int? expected = Missing(source, slot) ? null : Reading(source, slot, replaced) + increment;
                bool found = row.Values.TryGetValue(page.Columns[i].Id, out double actual);
                if (found != expected.HasValue || (found && actual != expected))
                    throw new InvalidDataException($"Incorrect value or gap at slot {slot}, column {i}.");
                if (found)
                    present++;
            }
            Require(present == row.Values.Count, "Unexpected column.");
        }
    }
}
