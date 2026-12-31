using System.Runtime.CompilerServices;
using FluentAssertions;
using Xunit;
using Point = Aion.TimeSeriesPoint<double>;

namespace Aion.Formulas.Test;

public sealed class FormulaPlanTest
{
    private static readonly Guid _load = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid _solar = Guid.Parse("00000000-0000-0000-0000-000000000002");
    private static readonly DateTimeOffset _start = DateTimeOffset.UnixEpoch;

    // Fixed output from Workbench's original v1 binder, including escaped operators and token offsets.
    private const string SavedPlan =
        """{"LanguageVersion":1,"Nodes":[""" +
        """{"$type":"series","SeriesId":"00000000-0000-0000-0000-000000000002"},""" +
        """{"$type":"unary","Operator":"-","Operand":0},""" +
        """{"$type":"series","SeriesId":"00000000-0000-0000-0000-000000000001"},""" +
        """{"$type":"literal","Value":2},""" +
        """{"$type":"binary","Operator":"*","Left":2,"Right":3},""" +
        """{"$type":"binary","Operator":"\u002B","Left":1,"Right":4},""" +
        """{"$type":"rollup","Function":"sum","Operand":5,"Target":6}],"Offsets":[5,4,13,20,18,11,0]}""";

    [Theory]
    [InlineData(MissingValuePolicy.Intersection, "AF9BC2FB239AE08A76DA67D4FEBDA031EB2F62780B401248EF430D678D4E091C")]
    [InlineData(MissingValuePolicy.UnionWithZero, "BECE9114339595E26D2171CFEFB5747A981B1D0B4D7FC2B3B0A8B30DA28A74DB")]
    [InlineData(MissingValuePolicy.Throw, "87DFD09DE57C7BC53A2B53967D6B59EA76A6A8384150A11E22D9E391B285A7D8")]
    public void CompilesAndEvaluatesVersionOnePlansWithoutChangingTheirIdentity(MissingValuePolicy policy, string hash)
    {
        var engine = FormulaEngine.FromBindings([
            new(_load, "load", Granularity.Hour, "kW"),
            new(_solar, "solar", Granularity.Hour, "kW")
        ], checkUnits: true);
        var compiled = engine.Compile("sum(-solar + load * 2, 1d)", new FormulaOptions(policy));
        compiled.CanonicalJson.Should().Be(SavedPlan);
        Convert.ToHexString(compiled.Hash).Should().Be(hash);
        var plan = FormulaEngine.Restore(SavedPlan, policy);
        plan.Dependencies.Should().Equal(_load, _solar);
        plan.MissingValuePolicy.Should().Be(policy);

        var inputs = new Dictionary<Guid, IEnumerable<Point>>
        {
            [_load] = [new(_start, 5)],
            [_solar] = [new(_start.ToOffset(TimeSpan.FromHours(-4)), 3)]
        };
        FormulaEngine.Evaluate(plan, inputs).Should().Equal(new Point(_start, 7));
    }

    [Fact]
    public void RejectsUnknownVersionsAndInvalidTreeLinksBeforeEvaluation()
    {
        var version = SavedPlan.Replace("\"LanguageVersion\":1", "\"LanguageVersion\":2");
        Assert.Throws<FormulaException>(() => FormulaEngine.Restore(version, MissingValuePolicy.Intersection))
            .Message.Should().Contain("version");
        var cycle = SavedPlan.Replace("\"Operand\":5", "\"Operand\":6");
        Assert.Throws<FormulaException>(() => FormulaEngine.Restore(cycle, MissingValuePolicy.Intersection));
        Assert.Throws<FormulaException>(() => FormulaEngine.Restore("{", MissingValuePolicy.Intersection));
    }

    [Fact]
    public async Task EvaluatesAcrossInputBatchesAndFlushesOnlyAtTheEnd()
    {
        var plan = FormulaEngine.Restore(SavedPlan, MissingValuePolicy.UnionWithZero);
        var source = new Source(
            Batch([new(_start, 5)], [new(_start, 3)]),
            Batch([new(_start.AddHours(23), 2)], []),
            Batch([], [new(_start.AddHours(24), 1)]),
            Batch([new(_start.AddHours(25), 6)], []));
        var result = new List<Point>();
        await foreach (var point in FormulaEngine.EvaluateAsync(plan, source, _start, _start.AddDays(2)))
        {
            if (result.Count == 0)
                source.BatchesRead.Should().Be(3);
            result.Add(point);
        }
        source.Range.Should().Be((_start, _start.AddDays(2)));
        result.Should().Equal(new Point(_start, 11), new Point(_start.AddDays(1), 11));
        source.Closed.Should().BeTrue();
    }

    [Fact]
    public async Task CancellationDisposesTheSourceWithoutReadingAnotherBatch()
    {
        var plan = FormulaEngine.Restore(SavedPlan, MissingValuePolicy.Intersection);
        var source = new Source(
            Batch([new(_start, 5)], [new(_start, 3)]),
            Batch([new(_start.AddDays(1), 2)], []),
            Batch([], [new(_start.AddDays(2), 1)]));
        using var cancellation = new CancellationTokenSource();
        await using var results = FormulaEngine.EvaluateAsync(plan, source).GetAsyncEnumerator(cancellation.Token);
        (await results.MoveNextAsync()).Should().BeTrue();
        cancellation.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => results.MoveNextAsync().AsTask());
        source.Token.Should().Be(cancellation.Token);
        source.BatchesRead.Should().Be(2);
        source.Closed.Should().BeTrue();
    }

    [Fact]
    public async Task CheckedPlanRestoredAfterRenameMatchesLiveInputs()
    {
        var original = FormulaEngine.FromBindings([
            new(_load, "load", Granularity.Hour, "kW"),
            new(_solar, "solar", Granularity.Hour, "kW")
        ], checkUnits: true).Compile("load - solar");
        var load = TimeSeries<double>.Create(Granularity.Hour);
        var solar = TimeSeries<double>.Create(Granularity.Hour);
        load[_start] = 5;
        solar[_start] = 3;
        var engine = new FormulaEngine(checkUnits: true);
        engine.Register(new FormulaBinding(_load, "heat", load.Granularity, "kW"), load);
        engine.Register(new FormulaBinding(_solar, "roof", solar.Granularity, "kW"), solar);
        var renamed = engine.Compile("heat - roof");
        renamed.Hash.Should().Equal(original.Hash);

        var restored = FormulaEngine.Restore(original.CanonicalJson, original.MissingValuePolicy);
        var source = new Source(Batch([new(_start, 5)], [new(_start, 3)]));
        var points = new List<Point>();
        await foreach (var point in FormulaEngine.EvaluateAsync(restored, source))
            points.Add(point);
        points.Should().Equal(engine.Evaluate(renamed).GetUtcPoints());
        points.Single().Value.Should().Be(2);
    }

    [Fact]
    public async Task RegisteredInputsAndPagesAgreeAcrossGapsAndRollupBoundaries()
    {
        var load = TimeSeries<double>.Create(Granularity.Hour);
        var solar = TimeSeries<double>.Create(Granularity.Hour);
        load[_start] = 5;
        solar[_start] = 3;
        load[_start.AddHours(1)] = 2;
        var engine = new FormulaEngine();
        engine.Register("load", load.WithMetadata(42), _load);
        engine.Register("solar", solar, _solar);
        var plan = engine.Compile("sum(load * solar + load, 1d)", new(MissingValuePolicy.UnionWithZero));
        var source = new Source(Batch([new(_start, 5)], [new(_start, 3)]),
            Batch([new(_start.AddHours(1), 2)], []));
        var points = new List<Point>();
        await foreach (var point in FormulaEngine.EvaluateAsync(plan, source))
            points.Add(point);
        points.Should().Equal(engine.Evaluate(plan).GetUtcPoints());
        points.Single().Value.Should().Be(22);
        Assert.Throws<FormulaException>(() => engine.Evaluate("load * solar", new FormulaOptions(MissingValuePolicy.Throw)));
    }

    private static SeriesBatch<double> Batch(Point[] load, Point[] solar) =>
        new(new Dictionary<Guid, IEnumerable<Point>> { [_load] = load, [_solar] = solar });

    private sealed class Source(params SeriesBatch<double>[] batches) : ISeriesDataSource<double>
    {
        public int BatchesRead { get; private set; }
        public bool Closed { get; private set; }
        public (DateTimeOffset? From, DateTimeOffset? To) Range { get; private set; }
        public CancellationToken Token { get; private set; }

        public async IAsyncEnumerable<SeriesBatch<double>> ReadAsync(IReadOnlyCollection<Guid> seriesIds,
            DateTimeOffset? from, DateTimeOffset? to, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            seriesIds.Should().Equal(_load, _solar);
            Range = (from, to);
            Token = cancellationToken;
            try
            {
                foreach (var batch in batches)
                {
                    await Task.Yield();
                    BatchesRead++;
                    yield return batch;
                }
            }
            finally
            {
                Closed = true;
            }
        }
    }
}
