using FluentAssertions;
#if NODATIME
using Aion.NodaTime;
using NodaTime;
using DecimalSeries = Aion.NodaTime.NodaTimeSeries<decimal>;
using DecimalReadOnlySeries = Aion.NodaTime.IReadOnlyNodaTimeSeries<decimal>;
using DoubleSeries = Aion.NodaTime.NodaTimeSeries<double>;
using DecimalPoint = Aion.NodaTime.NodaTimeSeriesPoint<decimal>;
using Stamp = NodaTime.Instant;
using Zone = NodaTime.DateTimeZone;
#else
using DecimalSeries = Aion.TimeSeries<decimal>;
using DecimalReadOnlySeries = Aion.IReadOnlyTimeSeries<decimal>;
using DoubleSeries = Aion.TimeSeries<double>;
using DecimalPoint = Aion.TimeSeriesPoint<decimal>;
using Stamp = System.DateTimeOffset;
using Zone = System.TimeZoneInfo;
#endif

namespace Aion.Contracts;

public class TimeSeriesMetadataContractTest
{
    private static readonly Stamp _at = At(DateTimeOffset.UnixEpoch);

#if NODATIME
    private static Stamp At(DateTimeOffset utc) => Instant.FromDateTimeOffset(utc);
    private static Zone Berlin => DateTimeZoneProviders.Tzdb["Europe/Berlin"];
#else
    private static Stamp At(DateTimeOffset utc) => utc;
    private static Zone Berlin => TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
#endif

    [Theory]
    [InlineData("North meter / 1")]
    [InlineData("Rate")]
    [InlineData("_rate")]
    [InlineData("1rate")]
    [InlineData("rate-1")]
    [InlineData("raté")]
    public void ApplicationKeysCanIndexLiveViews(string key)
    {
        var data = DecimalSeries.Create(Granularity.Day);
        var meter = data.WithMetadata(new { DeviceId = key, DisplayName = "Rate" });
        var byDevice = new Dictionary<string, DecimalReadOnlySeries>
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
        var data = DoubleSeries.Create(Granularity.Hour, TimeSeriesProfile.MemoryEfficient);
        var tags = new Dictionary<string, string> { ["Plant A/42"] = "main" };
        var first = data.WithMetadata(tags);
        var second = data.WithMetadata(new { Label = "Load" });
        first.Count.Should().Be(0);
        first.Data.Should().BeSameAs(data);
        first.Metadata.Should().BeSameAs(tags);
        tags["Plant A/42"] = "backup";
        first.Metadata["Plant A/42"].Should().Be("backup");
        second.Metadata.Label.Should().Be("Load");
        first.Profile.Should().Be(TimeSeriesProfile.MemoryEfficient);

        data[_at] = 8;
        first[_at].Should().Be(8);
        second.TryGetValue(_at, out var value).Should().BeTrue();
        value.Should().Be(8);
        second.MinDate.Should().Be(_at);
        second.MaxDate.Should().Be(_at);
        first.GetUtcPoints().Should().Equal(data.GetUtcPoints());
        first.GetValues().Should().Equal(8);
        DecimalReadOnlySeries missing = null!;
        Assert.Throws<ArgumentNullException>("data", () => missing.WithMetadata(1));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ArithmeticIntersectsOrderedObservationsWithoutCopyingOnAttachment(bool irregular, bool custom)
    {
        DecimalSeries Create() => irregular
            ? DecimalSeries.CreateIrregular()
            : DecimalSeries.Create(Granularity.Hour);
        var a = Create();
        var b = Create();
        var source = new OrderedSource(a);
        DecimalReadOnlySeries input = custom ? source : a;
        var inner = input.WithMetadata(new Label("left"));
        var left = inner.WithMetadata(1);
        var right = b.WithMetadata(2);
        left.Data.Should().BeSameAs(inner);
        source.Reads.Should().Be(0);
        (left + right).Count.Should().Be(0);

        Stamp Hour(int hour) => At(DateTimeOffset.UnixEpoch.AddHours(hour).AddTicks(irregular ? 3 : 0));
        a[Hour(0)] = 6;
        a[Hour(1)] = 9;
        b[Hour(1)] = 3;
        b[Hour(2)] = 0;
        a[Hour(3)] = 8;
        b[Hour(3)] = 2;

        DecimalSeries sum = left + right;
        sum.GetUtcPoints().Should().Equal(new DecimalPoint(Hour(1), 12), new DecimalPoint(Hour(3), 10));
        if (custom && !irregular)
            sum.Profile.Should().Be(TimeSeriesProfile.Balanced);
        (left - right).GetUtcPoints().Should().Equal(new DecimalPoint(Hour(1), 6), new DecimalPoint(Hour(3), 6));
        (left * right).GetUtcPoints().Should().Equal(new DecimalPoint(Hour(1), 27), new DecimalPoint(Hour(3), 16));
        (left / right).GetUtcPoints().Should().Equal(new DecimalPoint(Hour(1), 3), new DecimalPoint(Hour(3), 4));
        a[Hour(1)].Should().Be(9);
        b[Hour(1)].Should().Be(3);
        var daily = DecimalSeries.Create(Granularity.Day).WithMetadata(3);
        Assert.Throws<InvalidOperationException>(() => left + daily);
        b[Hour(1)] = 0;
        Assert.Throws<DivideByZeroException>(() => left / right);
    }

    [Fact]
    public void NestedViewsPreserveCalendarForSubsequentRollups()
    {
        var zone = Berlin;
        var data = DecimalSeries.Create(Granularity.Hour, timeZone: zone);
        var first = At(new DateTimeOffset(2026, 3, 28, 23, 0, 0, TimeSpan.Zero));
        var second = At(new DateTimeOffset(2026, 3, 29, 22, 0, 0, TimeSpan.Zero));
        data[first] = 3;
        data[second] = 4;
        var view = data.WithMetadata("Berlin").WithMetadata(1);

        view.TimeZone.Should().BeSameAs(zone);
        view.CalendarId.Should().Be(zone.Id);
        view.CalendarVersion.Should().Be(data.CalendarVersion);
        var sum = view + view;
        sum.TimeZone.Should().BeSameAs(zone);
        sum.CalendarId.Should().Be(zone.Id);
        sum.CalendarVersion.Should().Be(data.CalendarVersion);
        sum.Sum(Granularity.Day).GetUtcPoints().Should().Equal(new DecimalPoint(first, 6), new DecimalPoint(second, 8));
    }

    [Fact]
    public void CustomUtcReaderSuppliesValuesAndZonedPoints()
    {
        var series = DecimalSeries.Create(Granularity.Hour);
        series[_at] = 4;
        DecimalReadOnlySeries custom = new OrderedSource(series);
        custom.TimeZone.Should().BeSameAs(Zone.Utc);
        custom.GetValues().Should().Equal(4m);
        var point = custom.GetZonedPoints().Single();
        point.Value.Should().Be(4);
#if NODATIME
        point.Timestamp.Should().Be(_at.InUtc());
#else
        point.Timestamp.EqualsExact(_at).Should().BeTrue();
#endif
    }

    [Fact]
    public void CustomZonedSourceWithoutRulesIsRejectedBeforeEnumeration()
    {
        var plain = DecimalSeries.Create(Granularity.Day);
        var custom = new OrderedSource(plain) { CalendarId = "Custom calendar" };
        var labeledCustom = custom.WithMetadata(1);
        var labeledPlain = plain.WithMetadata(2);

        Assert.Throws<NotSupportedException>(() => labeledCustom.GetZonedPoints().ToArray());
        Assert.Throws<InvalidOperationException>(() => labeledCustom + labeledPlain);
        Assert.Throws<InvalidOperationException>(() => labeledPlain + labeledCustom);
        custom.Reads.Should().Be(0);
    }

    private sealed record Label(string Name);

    private sealed class OrderedSource(DecimalSeries data) : DecimalReadOnlySeries
    {
        public int Reads { get; private set; }
        public string CalendarId { get; init; } = "UTC";
        public Granularity Granularity => data.Granularity;
        public int Count => throw new NotSupportedException();
        public Stamp MinDate => throw new NotSupportedException();
        public Stamp MaxDate => throw new NotSupportedException();
        public decimal this[Stamp timestamp] => throw new NotSupportedException();
        public bool TryGetValue(Stamp timestamp, out decimal value) => throw new NotSupportedException();
        public IEnumerable<DecimalPoint> GetUtcPoints()
        {
            Reads++;
            return data.GetUtcPoints();
        }
    }
}
