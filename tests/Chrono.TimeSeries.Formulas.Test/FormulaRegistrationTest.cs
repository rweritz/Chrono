using Chrono.TimeSeries.Named;
using FluentAssertions;
using Xunit;

namespace Chrono.TimeSeries.Formulas.Test;

public class FormulaRegistrationTest
{
    private sealed record Sensor(string DeviceId, string[] Tags);

    [Fact]
    public void ApplicationKeysAndTagsStayIndependentOfAliasesAndResults()
    {
        var at = DateTimeOffset.UnixEpoch;
        var a = TimeSeries<double>.Create(Granularity.Hour);
        var b = TimeSeries<double>.Create(Granularity.Hour);
        a[at] = 8;
        b[at] = 3;
        var load = a.WithMetadata(new Sensor("Plant A/42", ["indoor", "main"]));
        var solar = b.WithMetadata(new Sensor("Roof-7", ["outdoor"]));
        var byDevice = new Dictionary<string, TimeSeries<double, Sensor>>
        {
            [load.Metadata.DeviceId] = load,
            [solar.Metadata.DeviceId] = solar
        };
        var indoor = byDevice.Values.Where(s => s.Metadata.Tags.Contains("indoor"));
        indoor.Should().Equal(load);
        var net = (load - solar).WithMetadata(new { Label = "Net" });
        net.Metadata.Label.Should().Be("Net");
        net[at].Should().Be(5);

        var engine = new FormulaEngine();
        var id = engine.Register("load", load);
        engine.Register("solar", solar);
        engine.Evaluate("load - solar")[at].Should().Be(5);
        engine.Evaluate("load * solar")[at].Should().Be(24);
        engine.Evaluate("load / solar")[at].Should().Be(8d / 3);
        engine.Compile("load").Dependencies.Should().Equal(id);
        engine.Compile("load").CanonicalJson.Should().NotContain("Plant A");
        var graph = new CalculationGraph(engine);
        var product = graph.Define("product", "load * solar");
        var ratio = graph.Define("ratio", "product / solar");
        graph.PlanAffected([id]).Should().Equal(product, ratio);
        Assert.Throws<FormulaException>(() => graph.Define("product", "ratio"));
        graph.Calculate()["ratio"][at].Should().Be(8);
        a[at] = 10;
        graph.Calculate()["ratio"][at].Should().Be(10);
    }

    [Fact]
    public void RejectsInvalidRegistrationsAndIncompatiblePeriods()
    {
        var engine = new FormulaEngine();
        var data = TimeSeries<double>.Create(Granularity.Hour);
        var id = engine.Register("a", data);
        Assert.Throws<ArgumentException>(() => engine.Register("Plant A/42", data));
        Assert.Throws<ArgumentException>(() => engine.Register("a", data));
        Assert.Throws<ArgumentException>(() => engine.Register("b", data, id));
        Assert.Throws<ArgumentOutOfRangeException>(() => engine.Register("b", data, Guid.Empty));
        engine.Register("b", TimeSeries<double>.Create(Granularity.Day));
        Assert.Throws<FormulaException>(() => engine.Compile("a * b")).Diagnostic.Start.Should().Be(2);
    }

    [Fact]
    public void MetadataOnlyBindingsUseStableIdsAcrossRenames()
    {
        var id = Guid.NewGuid();
        var engine = FormulaEngine.FromBindings([new(id, "load", Granularity.Hour)]);
        var plan = engine.Compile("load * load");
        var other = new FormulaEngine();
        var data = TimeSeries<double>.Create(Granularity.Hour);
        other.Register("renamed", data, id);
        data[DateTimeOffset.UnixEpoch] = 3;
        other.Evaluate(plan)[DateTimeOffset.UnixEpoch].Should().Be(9);
        other.Compile("renamed * renamed").Hash.Should().Equal(plan.Hash);
    }

    [Fact]
    public void EmptyCatalogUnitsAreStillChecked()
    {
        var catalog = new SeriesCatalog<double>();
        var data = TimeSeries<double>.Create(Granularity.Hour);
        catalog.Add("a", "A", "", data);
        catalog.Add("b", "B", "kW", data);
        var engine = new FormulaEngine(catalog);
        Assert.Throws<FormulaException>(() => engine.Compile("a + b"));
        Assert.Throws<FormulaException>(() => engine.Compile("a * a"));
        Assert.Throws<FormulaException>(() => engine.Compile("a / a"));
        engine.Compile("a / a", new(OutputUnit: "ratio")).OutputUnit.Should().Be("ratio");
    }
}
