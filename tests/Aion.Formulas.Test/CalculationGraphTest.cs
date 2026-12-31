using FluentAssertions;
using Xunit;

namespace Aion.Formulas.Test;

public sealed class CalculationGraphTest
{
    private static readonly DateTimeOffset _at = DateTimeOffset.UnixEpoch;

    [Fact]
    public void CycleCheckVisitsSharedInputsOnlyOnceAndStopsAtTheEditedSeries()
    {
        Guid target = Guid.NewGuid(), left = Guid.NewGuid(), right = Guid.NewGuid(), shared = Guid.NewGuid();
        var visited = new HashSet<Guid>();
        IEnumerable<Guid> Inputs(Guid id)
        {
            visited.Add(id).Should().BeTrue();
            return id == shared ? [] : [shared];
        }

        CalculationGraph.WouldCreateCycle(target, [left, right], Inputs).Should().BeFalse();
        visited.Should().BeEquivalentTo([left, right, shared]);
        visited.Clear();
        CalculationGraph.WouldCreateCycle(shared, [left], Inputs).Should().BeTrue();
        visited.Should().Equal(left);
    }

    [Fact]
    public void ReplacingAnEarlierDefinitionCanReorderThePlanWithoutRebindingConsumers()
    {
        var engine = new FormulaEngine(checkUnits: true);
        var data = TimeSeries<double>.Create(Granularity.Hour);
        data[_at] = 4;
        engine.Register(new FormulaBinding(Guid.NewGuid(), "load", data.Granularity, "kW"), data);
        var graph = new CalculationGraph(engine);
        var first = graph.Define("first", "load + 1");
        var total = graph.Define("total", "first + load");
        var later = graph.Define("later", "load * 2");

        first.Unit.Should().Be("kW");
        first.Granularity.Should().Be(Granularity.Hour);
        graph.Define("first", "later + 1").Should().BeSameAs(first);
        graph.Plan().Should().Equal(later, first, total);
        var results = graph.Calculate();
        results.Keys.Should().BeEquivalentTo("first", "total", "later");
        results["total"][_at].Should().Be(13);

        data[_at] = 5;
        graph.Calculate()["total"][_at].Should().Be(16);
    }

    [Fact]
    public void AffectedPlanIncludesEachConsumerOnceAndSkipsIndependentBranches()
    {
        var load = new FormulaBinding(Guid.NewGuid(), "load", Granularity.Hour, "kW");
        var solar = new FormulaBinding(Guid.NewGuid(), "solar", Granularity.Hour, "kW");
        var engine = FormulaEngine.FromBindings([load, solar], checkUnits: true);
        var graph = new CalculationGraph(engine);
        var first = graph.Define("first", "load + 1");
        var second = graph.Define("second", "load + solar");
        graph.Define("independent", "solar * 2");
        var total = graph.Define("total", "first + second");

        var affected = graph.PlanAffected([load.Id]);
        affected.Should().BeEquivalentTo([first, second, total]);
        affected.Last().Should().Be(total);
        graph.PlanAffected([first.Id]).Should().Equal(first, total);
        graph.PlanAffected([]).Should().BeEmpty();

        graph.Define("first", "solar");
        graph.PlanAffected([load.Id]).Should().Equal(second, total);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AddedSourcesCannotSilentlyShadowDerivedSeries(bool duplicateId)
    {
        var engine = new FormulaEngine(checkUnits: true);
        var data = TimeSeries<double>.Create(Granularity.Hour);
        engine.Register(new FormulaBinding(Guid.NewGuid(), "load", data.Granularity, "kW"), data);
        var graph = new CalculationGraph(engine);
        var net = graph.Define("net", "load + 1");
        var conflict = new FormulaBinding(duplicateId ? net.Id : Guid.NewGuid(),
            duplicateId ? "other" : "net", data.Granularity, "kW");
        engine.Register(conflict, data);
        Assert.Throws<InvalidOperationException>(() => graph.Calculate());
    }

    [Fact]
    public void InvalidEditsLeaveTheCurrentGraphIntact()
    {
        var engine = new FormulaEngine(checkUnits: true);
        var data = TimeSeries<double>.Create(Granularity.Hour);
        data[_at] = 2;
        engine.Register(new FormulaBinding(Guid.NewGuid(), "load", data.Granularity, "kW"), data);
        engine.Register(new FormulaBinding(Guid.NewGuid(), "price", data.Granularity, "USD"), data);
        var graph = new CalculationGraph(engine);
        graph.Define("first", "load + 1");
        graph.Define("second", "first * 2");

        Assert.Throws<FormulaException>(() => graph.Define("first", "first")).Message.Should().Contain("cycle");
        Assert.Throws<FormulaException>(() => graph.Define("first", "second + 1")).Message.Should().Contain("cycle");
        Assert.Throws<FormulaException>(() => graph.Define("first", "price"));
        Assert.Throws<ArgumentException>(() => graph.Define("load", "price"));
        Assert.Throws<ArgumentException>(() => graph.Define("bad name", "load"));
        graph.Calculate()["second"][_at].Should().Be(6);
    }
}
