using FluentAssertions;

namespace Aion.Test;

public class TimeSeriesMetadataTest
{
    private static readonly DateTimeOffset _at = DateTimeOffset.UnixEpoch;

    [Theory]
    [InlineData("North meter / 1")]
    [InlineData("Rate")]
    [InlineData("_rate")]
    [InlineData("1rate")]
    [InlineData("rate-1")]
    [InlineData("raté")]
    public void ApplicationKeysCanIndexLiveViews(string key)
    {
        var data = TimeSeries<decimal>.Create(Granularity.Day);
        var meter = data.WithMetadata(new { DeviceId = key, DisplayName = "Rate" });
        var byDevice = new Dictionary<string, IReadOnlyTimeSeries<decimal>>
        {
            [meter.Metadata.DeviceId] = meter
        };
        data[_at] = 2.5m;

        byDevice[key].Granularity.Should().Be(Granularity.Day);
        byDevice[key][_at].Should().Be(2.5m);
    }

    [Fact]
    public void IndependentViewsShareLiveDataAndRetainTheSuppliedProperties()
    {
        var data = TimeSeries<double>.Create(Granularity.Hour);
        var tags = new Dictionary<string, string> { ["Plant A/42"] = "main" };
        var first = data.WithMetadata(tags);
        var second = data.WithMetadata(new { Label = "Load" });
        first.Count.Should().Be(0);
        first.Data.Should().BeSameAs(data);
        first.Metadata.Should().BeSameAs(tags);
        second.Metadata.Label.Should().Be("Load");

        data[_at] = 8;
        first[_at].Should().Be(8);
        second.TryGetValue(_at, out var value).Should().BeTrue();
        value.Should().Be(8);
        second.MinDate.Should().Be(_at);
        second.MaxDate.Should().Be(_at);
        first.GetPoints().Should().Equal(data.GetPoints());
        Assert.Throws<ArgumentNullException>(() => new TimeSeries<double, int>(null!, 1));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ArithmeticIntersectsOrderedObservationsWithoutCopyingOnAttachment(bool irregular, bool custom)
    {
        TimeSeries<decimal> Create() => irregular
            ? TimeSeries<decimal>.CreateIrregular()
            : TimeSeries<decimal>.Create(Granularity.Hour);
        var a = Create();
        var b = Create();
        var source = new OrderedSource(a);
        IReadOnlyTimeSeries<decimal> input = custom ? source : a;
        var left = input.WithMetadata(1);
        var right = b.WithMetadata(2);
        source.Reads.Should().Be(0);
        (left + right).Count.Should().Be(0);

        var at = irregular ? _at.AddTicks(3) : _at;
        a[at] = 6;
        a[at.AddHours(1)] = 9;
        b[at.AddHours(1)] = 3;
        b[at.AddHours(2)] = 0;
        a[at.AddHours(3)] = 8;
        b[at.AddHours(3)] = 2;

        TimeSeries<decimal> sum = left + right;
        sum.GetPoints().Should().Equal((a + b).GetPoints());
        (left - right).GetPoints().Should().Equal((a - b).GetPoints());
        (left * right).GetPoints().Should().Equal((a * b).GetPoints());
        (left / right).GetPoints().Should().Equal((a / b).GetPoints());
        a[at.AddHours(1)].Should().Be(9);
        b[at.AddHours(1)].Should().Be(3);
        var daily = TimeSeries<decimal>.Create(Granularity.Day).WithMetadata(3);
        Assert.Throws<InvalidOperationException>(() => left + daily);
        b[at.AddHours(1)] = 0;
        Assert.Throws<DivideByZeroException>(() => left / right);
    }

    private sealed class OrderedSource(TimeSeries<decimal> data) : IReadOnlyTimeSeries<decimal>
    {
        public int Reads { get; private set; }
        public Granularity Granularity => data.Granularity;
        public int Count => throw new NotSupportedException();
        public DateTimeOffset MinDate => throw new NotSupportedException();
        public DateTimeOffset MaxDate => throw new NotSupportedException();
        public decimal this[DateTimeOffset timestamp] => throw new NotSupportedException();
        public bool TryGetValue(DateTimeOffset timestamp, out decimal value) => throw new NotSupportedException();
        public IEnumerable<TimeSeriesPoint<decimal>> GetPoints()
        {
            Reads++;
            return data.GetPoints();
        }
    }
}
