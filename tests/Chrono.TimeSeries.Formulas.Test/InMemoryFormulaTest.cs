using Chrono.TimeSeries.Named;
using FluentAssertions;
using Xunit;

namespace Chrono.TimeSeries.Formulas.Test;

public sealed class InMemoryFormulaTest
{
    private static readonly DateTimeOffset _start = DateTimeOffset.UnixEpoch;

    [Fact]
    public void MixedFormulaReadsLogicalSlotsAndIncludesTheLastStepwiseSlot()
    {
        var catalog = new SeriesCatalog<double>();
        var rate = new StepwiseTimeSeries<double>(Period.Hour, _start, _start.AddHours(3), 5);
        var demand = new FixedSlotTimeSeries<double>(Period.Hour)
        {
            [_start] = 2,
            [_start.AddHours(2)] = 3,
            [_start.AddHours(3)] = 4
        };
        catalog.Add("rate", "Rate", "kW", rate);
        catalog.Add("demand", "Demand", "kW", demand);
        var engine = new FormulaEngine(catalog);

        var net = engine.Evaluate("rate - demand");
        net.ExplicitPointCount.Should().Be(3);
        net.TryGetValue(_start.AddHours(1), out _).Should().BeFalse();
        net[_start.AddHours(2)].Should().Be(2);
        net[_start.AddHours(3)].Should().Be(1);

        var daily = engine.Compile("sum(rate - demand, 1d)", new FormulaOptions(MissingValuePolicy.UnionWithZero));
        engine.Evaluate(daily)[_start].Should().Be(11);
        rate[_start.AddHours(1)] = 7;
        engine.Evaluate(daily)[_start].Should().Be(13);
    }

    [Fact]
    public void MetadataOnlyCatalogCanCompileAndResolveCalendarDataOnDemand()
    {
        var series = new SeriesDescriptor(Guid.NewGuid(), "sales", "Sales", "EUR", Period.Month);
        var engine = new FormulaEngine(new SeriesCatalog([series]));
        var compiled = engine.Compile("sum(sales, 1y)");
        var data = new DynamicSlotTimeSeries<double>(Period.Month)
        {
            [_start] = 10, [_start.AddMonths(11)] = 20, [_start.AddMonths(12)] = 40
        };
        var result = FormulaEngine.Evaluate(compiled, id =>
        {
            id.Should().Be(series.Id);
            return data;
        });

        result.Period.Should().Be(Period.Year);
        result[_start].Should().Be(30);
        result[_start.AddYears(1)].Should().Be(40);
    }
}
