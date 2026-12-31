using FluentAssertions;
using Xunit;

namespace Aion.Formulas.Test;

public class FormulaRegistrationTest
{
    private sealed record Sensor(string DeviceId, string[] Tags);

    [Fact]
    public void DeviceMetadataDoesNotEnableUnitChecks()
    {
        var data = TimeSeries<double>.Create(Granularity.Hour);
        data[DateTimeOffset.UnixEpoch] = 8;
        var load = data.WithMetadata(new { DeviceId = "Plant A/42", Unit = "kW" });
        var byDevice = new Dictionary<string, IReadOnlyTimeSeries<double>>
        {
            [load.Metadata.DeviceId] = load
        };

        var engine = new FormulaEngine();
        engine.Register("load", byDevice["Plant A/42"]);
        var result = engine.Evaluate("load + load");
        result[DateTimeOffset.UnixEpoch].Should().Be(16);
        data[DateTimeOffset.UnixEpoch] = 3;
        engine.Evaluate("load * load")[DateTimeOffset.UnixEpoch].Should().Be(9);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DuplicateIdOrAliasLeavesOriginalBindingAndDataIntact(bool repeatId)
    {
        var data = TimeSeries<double>.Create(Granularity.Day);
        var original = new FormulaBinding(Guid.NewGuid(), "a", data.Granularity, "");
        var otherId = Guid.NewGuid();
        var conflict = new FormulaBinding(repeatId ? original.Id : otherId,
            repeatId ? "b" : original.Name, data.Granularity, "");
        var engine = new FormulaEngine(checkUnits: true);
        engine.Register(original, data);

        Assert.Throws<ArgumentException>(() => engine.Register(conflict, TimeSeries<double>.Create(data.Granularity)));
        Assert.Throws<ArgumentException>(() => FormulaEngine.FromBindings([original, conflict], checkUnits: true));
        Assert.Throws<FormulaException>(() => engine.Compile("b"));
        engine.Register(new FormulaBinding(otherId, "b", data.Granularity, ""), data);
        engine.Compile("a").Dependencies.Should().Equal(original.Id);
        data[DateTimeOffset.UnixEpoch] = 8;
        engine.Evaluate("a + b")[DateTimeOffset.UnixEpoch].Should().Be(16);
    }

    [Fact]
    public void CheckedBindingsValidateUnitAndPeriodBeforeAcceptingData()
    {
        var data = TimeSeries<double>.Create(Granularity.Hour);
        var engine = new FormulaEngine(checkUnits: true);
        var id = Guid.NewGuid();
        var missingUnit = new FormulaBinding(id, "a", data.Granularity);
        Assert.Throws<ArgumentException>(() => FormulaEngine.FromBindings([missingUnit], checkUnits: true));
        Assert.Throws<ArgumentException>(() => engine.Register(missingUnit, data));
        Assert.Throws<ArgumentException>(() => engine.Register("a", data, id));
        var daily = new FormulaBinding(id, "a", Granularity.Day, "");
        Assert.Throws<ArgumentException>(() => engine.Register(daily, data));
        var plan = FormulaEngine.FromBindings([daily], checkUnits: true).Compile("a");
        Assert.Throws<ArgumentException>(() => FormulaEngine.Evaluate(plan, _ => data));
        engine.Register(new FormulaBinding(id, "a", data.Granularity, ""), data).Should().Be(id);
        Assert.Throws<ArgumentException>(() => engine.Evaluate(plan));
    }

    [Fact]
    public void RegistrationCompilationAndPlanningOnlyReadThePeriod()
    {
        var engine = new FormulaEngine(checkUnits: true);
        var input = new FormulaBinding(Guid.NewGuid(), "a", Granularity.Hour, "kW");
        engine.Register(input, new UnreadableSeries());
        var graph = new CalculationGraph(engine);
        var output = graph.Define("b", "sum(a, 1d)");
        graph.PlanAffected([input.Id]).Should().Equal(output);
        output.Granularity.Should().Be(Granularity.Day);
    }

    private sealed class UnreadableSeries : IReadOnlyTimeSeries<double>
    {
        public Granularity Granularity => Granularity.Hour;
        public int Count => throw new InvalidOperationException();
        public DateTimeOffset MinDate => throw new InvalidOperationException();
        public DateTimeOffset MaxDate => throw new InvalidOperationException();
        public double this[DateTimeOffset timestamp] => throw new InvalidOperationException();
        public bool TryGetValue(DateTimeOffset timestamp, out double value) => throw new InvalidOperationException();
        public IEnumerable<TimeSeriesPoint<double>> GetUtcPoints() => throw new InvalidOperationException();
    }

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
    public void EmptyUnitsAreStillChecked()
    {
        var engine = new FormulaEngine(checkUnits: true);
        var data = TimeSeries<double>.Create(Granularity.Hour);
        engine.Register(new FormulaBinding(Guid.NewGuid(), "a", data.Granularity, ""), data);
        engine.Register(new FormulaBinding(Guid.NewGuid(), "b", data.Granularity, "kW"), data);
        Assert.Throws<FormulaException>(() => engine.Compile("a + b"));
        Assert.Throws<FormulaException>(() => engine.Compile("a * a"));
        Assert.Throws<FormulaException>(() => engine.Compile("a / a"));
        engine.Compile("a / a", new(OutputUnit: "ratio")).OutputUnit.Should().Be("ratio");
    }
}
