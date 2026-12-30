using FluentAssertions;
using Xunit;

namespace Chrono.Named.Test;

public class SeriesCatalogTest
{
    [Fact]
    public void MetadataCatalogResolvesStableIdsAndNamesIndependentlyOfLabels()
    {
        var meter = new SeriesDescriptor(Guid.NewGuid(), "meter_1", "Load", "kW", Granularity.Hour);
        var other = new SeriesDescriptor(Guid.NewGuid(), "meter_2", "Load", "kW", Granularity.NonStandard);
        ISeriesCatalog catalog = new SeriesCatalog([meter, other]);

        catalog.Get(meter.Id).Should().Be(meter);
        catalog.Get(other.Name).Should().Be(other);
        catalog.TryGet(meter.Name, out var found).Should().BeTrue();
        found.Should().Be(meter);
        catalog.TryGet("Meter_1", out _).Should().BeFalse();
        catalog.GetAll().Should().BeEquivalentTo([meter, other]);
        meter.Alignment.Should().Be("UTC");
        other.Alignment.Should().Be("Unrestricted");
    }

    [Fact]
    public void MissingSeriesDoesNotCreateAnEntry()
    {
        var catalog = new SeriesCatalog<double>();
        var id = Guid.NewGuid();

        catalog.Invoking(c => c.Get(id)).Should().Throw<KeyNotFoundException>();
        catalog.Invoking(c => c.Get("missing")).Should().Throw<KeyNotFoundException>();
        catalog.Invoking(c => c.GetData(id)).Should().Throw<KeyNotFoundException>();
        catalog.GetAll().Should().BeEmpty();
    }

    [Fact]
    public void InMemoryCatalogInfersPeriodAndKeepsLiveData()
    {
        var data = TimeSeries<decimal>.Create(Granularity.Day);
        var catalog = new SeriesCatalog<decimal>();

        var descriptor = catalog.Add("price", "Daily price", "EUR", data);
        data[DateTimeOffset.UnixEpoch] = 2.5m;

        descriptor.Id.Should().NotBeEmpty();
        descriptor.Granularity.Should().Be(Granularity.Day);
        catalog.Get("price").Should().Be(descriptor);
        catalog.GetData(descriptor.Id)[DateTimeOffset.UnixEpoch].Should().Be(2.5m);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DuplicateIdOrNameLeavesBothIndexesAndDataIntact(bool repeatId)
    {
        var original = new SeriesDescriptor(Guid.NewGuid(), "a", "One", "", Granularity.Day);
        var duplicate = new SeriesDescriptor(repeatId ? original.Id : Guid.NewGuid(),
            repeatId ? "b" : original.Name, "Two", "", Granularity.Day);
        var data = TimeSeries<int>.Create(Granularity.Day);
        var catalog = new SeriesCatalog<int>();
        catalog.Add(new NamedTimeSeries<int>(original, data));

        var conflict = new NamedTimeSeries<int>(duplicate, TimeSeries<int>.Create(Granularity.Day));
        catalog.Invoking(c => c.Add(conflict)).Should().Throw<ArgumentException>();

        catalog.GetAll().Should().ContainSingle().Which.Should().Be(original);
        catalog.Get("a").Should().Be(original);
        catalog.TryGet("b", out _).Should().BeFalse();
        catalog.GetData(original.Id).Should().BeSameAs(data);
        if (!repeatId)
            catalog.Invoking(c => c.GetData(duplicate.Id)).Should().Throw<KeyNotFoundException>();
    }

    [Fact]
    public void RequiresMatchingPeriods()
    {
        var descriptor = new SeriesDescriptor(Guid.NewGuid(), "a", "One", "", Granularity.Day);
        var data = TimeSeries<int>.Create(Granularity.Hour);

        Action create = () => new NamedTimeSeries<int>(descriptor, data);
        create.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData("North meter / 1")]
    [InlineData("Rate")]
    [InlineData("_rate")]
    [InlineData("1rate")]
    [InlineData("rate-1")]
    [InlineData("raté")]
    public void AcceptsNamesOutsideFormulaSyntax(string name)
    {
        var catalog = new SeriesCatalog<int>();
        var descriptor = catalog.Add(name, "Rate", "", TimeSeries<int>.Create(Granularity.Day));
        catalog.Get(name).Should().Be(descriptor);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\n")]
    public void RejectsInvalidNames(string name)
    {
        Action create = () => new SeriesDescriptor(Guid.NewGuid(), name, "Rate", "", Granularity.Day);
        create.Should().Throw<ArgumentException>();
    }
}
