using System.Diagnostics;
using Chrono.Workbench.Persistence;

internal sealed partial class Fixture
{
    private readonly Guid[] _series = new Guid[SeriesCount];
    private readonly Guid[] _initial = new Guid[SeriesCount];
    private readonly Guid[] _current = new Guid[SeriesCount];

    public async Task MeasureAsync()
    {
        var sources = await SeriesLibrary.SearchAsync(database, "", true, null, SeriesCount, default);
        Require(sources.Count == SourceCount, "Run measure once on a freshly seeded database.");
        for (int i = 0; i < SourceCount; i++)
        {
            var source = sources.Single(s => s.DisplayName == $"Source {i}");
            _series[i] = source.Id;
            _initial[i] = source.CurrentVersionId!.Value;
        }

        // Two independent chains, each with two hops. The second branch can
        // accept a new candidate while the first recalculates.
        var definitions = new FormulaDefinitions(database);
        for (int i = SourceCount; i < SeriesCount; i++)
        {
            var input = i < SourceCount + 2 ? sources.Single(s => s.Id == _series[i % 2]).FormulaName : $"d{i - 2}";
            var saved = await definitions.CreateAsync(new($"Derived {i}", $"d{i}", Guid.NewGuid()),
                new($"{input} + 1", "kW", "Intersection"), default);
            Require(saved.Outcome == FormulaSaveOutcome.Accepted, "Formula was not accepted.");
            _series[i] = saved.SeriesId;
        }
        await CalculateAsync(4, "initial");
        await CheckHistoryAsync(1, _initial);
        _initial.CopyTo(_current, 0);
        await Report.StorageAsync(database, "initial");
        var wide = await MakeSheetAsync(SeriesCount, false);
        await PublishUnderLoadAsync(wide);
        await Report.StorageAsync(database, "recalculated");

        foreach (bool pinned in new[] { false, true })
        {
            var narrow = await MakeSheetAsync(2, pinned);
            var sheet = pinned ? await MakeSheetAsync(SeriesCount, true) : wide;
            await SampleAsync(narrow, 2, pinned);
            await SampleAsync(sheet, SeriesCount, pinned);
            await ScanAsync(sheet, pinned);
            await RollupAsync(sheet, pinned);
        }
    }

    private async Task<WindowTarget> MakeSheetAsync(int width, bool pinned)
    {
        var sheet = (await SheetStore.CreateAsync(database, $"Scale {width} {pinned}", default))!;
        var columns = Enumerable.Range(0, width).Select(i =>
            new SheetColumn(Guid.NewGuid(), _series[i], pinned ? "Pinned" : "FollowCurrent",
                pinned ? _initial[i] : null)).ToArray();
        Require(await SheetStore.ReplaceAsync(database, sheet.Definition with { Columns = columns },
            sheet.Revision, default), "Could not save benchmark sheet.");
        return new WindowTarget(sheet.Definition.Id);
    }

    private async Task CalculateAsync(int count, string phase)
    {
        var worker = new CalculationRunner(database);
        for (int i = 0; i < count; i++)
        {
            var clock = Stopwatch.StartNew();
            Require(await worker.RunOnceAsync(default), "Missing eligible calculation.");
            Report.Write("calculation", new { phase, index = i, ms = clock.Elapsed.TotalMilliseconds });
        }
    }

    private async Task PublishUnderLoadAsync(WindowTarget sheet)
    {
        var original = await ReadAsync(sheet, 0, 200);
        Check(original, 0, 200, SeriesCount, false, _initial);
        var position = Continue(original);
        var clock = Stopwatch.StartNew();
        var observed = _initial.ToArray();
        var writes = UpdateAsync();
        var times = new List<double>();
        var freshMs = new List<double>();
        do
        {
            var page = await ReadAsync(sheet, 0, 200, position, times);
            Check(page, 200, 200, SeriesCount, false, _initial);

            var fresh = await ReadAsync(sheet, 0, 200, samples: freshMs);
            for (int i = 0; i < SeriesCount; i++)
            {
                var column = fresh.Columns[i];
                Guid version = column.ResolvedVersionId!.Value;
                Require(version == column.CurrentVersionId &&
                    (version == observed[i] || observed[i] == _initial[i]), "Unexpected version transition.");
                observed[i] = version;
            }
            Check(fresh, 0, 200, SeriesCount, false, observed);
        } while (!writes.IsCompleted);
        await writes;
        var last = await ReadAsync(sheet, 0, 200, position, times);
        Check(last, 200, 200, SeriesCount, false, _initial);
        Require(last.Columns.Count(c => c.UsingOlderVersion) == 6, "Continuation did not retain the old versions.");
        Report.Write("concurrent", new { ms = clock.Elapsed.TotalMilliseconds, pageMs = times, freshMs });
        await CheckHistoryAsync(2, _current);
        for (int i = 0; i < SeriesCount; i++)
            Require(observed[i] == _initial[i] || observed[i] == _current[i], "Unpublished candidate was visible.");
    }

    private async Task UpdateAsync()
    {
        Task<Guid> ReplaceAsync(int i) => PublishAsync(i, new(_series[i], "Replacement", _initial[i], null));
        _current[0] = await ReplaceAsync(0);
        var firstBranch = CalculateAsync(2, "concurrent");
        var secondSource = ReplaceAsync(1);
        await Task.WhenAll(firstBranch, secondSource);
        _current[1] = await secondSource;
        await CalculateAsync(2, "after-replacement");
    }

    private async Task CheckHistoryAsync(int revision, Guid[] versions)
    {
        for (int i = 0; i < SeriesCount; i++)
        {
            int expected = i is 0 or 1 or >= SourceCount ? revision : 1;
            var history = (await SeriesHistory.ListAsync(database, _series[i], null, 3, default))!;
            Require(history.Count == expected && history[0].RevisionNumber == expected
                && history.All(v => v.PointCount == Points)
                && (i >= SourceCount && revision == 1 || history[^1].VersionId == _initial[i]),
                "Missing, duplicate, partial or changed version.");
            if (i < SourceCount)
            {
                Require(history[0].VersionId == versions[i], "Unexpected source version.");
                continue;
            }

            versions[i] = history[0].VersionId;
            var origin = (await SeriesHistory.GetOriginAsync(database, _series[i], versions[i], default))!;
            int input = i < SourceCount + 2 ? i % 2 : i - 2;
            Require(origin.Inputs.Count == 1 && origin.Inputs[0].SeriesId == _series[input]
                && origin.Inputs[0].VersionId == versions[input], "Incorrect direct lineage.");
        }
    }
}
