using FluentAssertions;
using Xunit;

namespace Aion.Formulas.Test;

public sealed class InMemoryFormulaTest
{
    private static readonly DateTimeOffset _start = DateTimeOffset.UnixEpoch;

    [Fact]
    public void FormulaReadsEveryPointInASegmentAndPreservesGapsInTheOtherInput()
    {
        var engine = new FormulaEngine(checkUnits: true);
        var rate = TimeSeries<double>.Create(Granularity.Hour, TimeSeriesProfile.MemoryEfficient);
        rate.SetSegment(_start, _start.AddHours(4), 5);
        var demand = TimeSeries<double>.Create(Granularity.Hour);
        demand[_start] = 2;
        demand[_start.AddHours(2)] = 3;
        demand[_start.AddHours(3)] = 4;
        engine.Register(new FormulaBinding(Guid.NewGuid(), "rate", rate.Granularity, "kW"), rate);
        engine.Register(new FormulaBinding(Guid.NewGuid(), "demand", demand.Granularity, "kW"), demand);

        var net = engine.Evaluate("rate - demand");
        net.Count.Should().Be(3);
        net.TryGetValue(_start.AddHours(1), out _).Should().BeFalse();
        net[_start.AddHours(2)].Should().Be(2);
        net[_start.AddHours(3)].Should().Be(1);

        var daily = engine.Compile("sum(rate - demand, 1d)", new FormulaOptions(MissingValuePolicy.UnionWithZero));
        engine.Evaluate(daily)[_start].Should().Be(11);
        rate[_start.AddHours(1)] = 7;
        engine.Evaluate(daily)[_start].Should().Be(13);
    }

    [Fact]
    public void IrregularResultsPreserveSubsecondTimestampsAcrossBatches()
    {
        var load = TimeSeries<double>.CreateIrregular();
        var engine = new FormulaEngine(checkUnits: true);
        engine.Register(new FormulaBinding(Guid.NewGuid(), "load", load.Granularity, "kW"), load);
        for (int i = 0; i < 4100; i++)
            load[_start.AddTicks(3L * i + 1)] = i;

        var result = engine.Evaluate("load * 2 + 1");

        result.Granularity.Should().Be(Granularity.NonStandard);
        result.Count.Should().Be(load.Count);
        result.GetUtcPoints().Should().Equal(load.GetUtcPoints().Select(point =>
            new TimeSeriesPoint<double>(point.Timestamp, point.Value * 2 + 1)));
    }

    [Fact]
    public void MetadataOnlyEngineCanCompileAndResolveCalendarDataOnDemand()
    {
        var series = new FormulaBinding(Guid.NewGuid(), "sales", Granularity.Month, "EUR");
        var engine = FormulaEngine.FromBindings([series], checkUnits: true);
        var compiled = engine.Compile("sum(sales, 1y)");
        var data = TimeSeries<double>.Create(Granularity.Month);
        data[_start] = 10;
        data[_start.AddMonths(11)] = 20;
        data[_start.AddMonths(12)] = 40;
        var result = FormulaEngine.Evaluate(compiled, id =>
        {
            id.Should().Be(series.Id);
            return data;
        });

        result.Granularity.Should().Be(Granularity.Year);
        result[_start].Should().Be(30);
        result[_start.AddYears(1)].Should().Be(40);
    }
}
