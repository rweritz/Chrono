using FluentAssertions;
using NodaTime;

namespace Chrono.TimeSeries.NodaTime.Test;

public class SnapshotStorageTest
{
    [Theory]
    [InlineData(TimeSeriesProfile.Performance)]
    [InlineData(TimeSeriesProfile.Balanced)]
    [InlineData(TimeSeriesProfile.MemoryEfficient)]
    public void CopiesIsolateDenseValuesCompressedRunsAndGaps(TimeSeriesProfile profile)
    {
        var native = TimeSeries<int>.Create(Granularity.Hour, new TimeSeriesOptions
        {
            Profile = profile,
            AlignMode = AlignMode.Truncate
        });

        var epoch = DateTimeOffset.UnixEpoch;
        for (int i = 0; i < 1024; i++)
            native[epoch.AddHours(i)] = i < 128 ? i : i < 512 ? i % 4 : i / 16;
        native.SetSegment(epoch.AddHours(1024), epoch.AddHours(3072), -1);
        native[epoch.AddHours(3073)] = 2;
        native[epoch.AddHours(3099)] = 3;
        native.Optimize();

        var expected = native.GetPoints().ToArray();
        var noda = native.ToNodaTimeSeries();
        var roundTrip = noda.ToDateTimeOffsetSeries();

        native[epoch] = 100;
        native.Remove(epoch.AddHours(128));
        native.SetSegment(epoch.AddHours(512), epoch.AddHours(1800), -2);
        native[epoch.AddHours(3099)] = 10;
        noda.AsDateTimeOffsetSeries().GetPoints().Should().Equal(expected);

        noda[Instant.FromUnixTimeSeconds(60)] = 200;
        noda.Remove(Instant.FromUnixTimeSeconds(3600));
        noda[Instant.FromUnixTimeSeconds(2000 * 3600)] = 9;
        native[epoch].Should().Be(100);
        native[epoch.AddHours(1)].Should().Be(1);
        native[epoch.AddHours(2000)].Should().Be(-1);

        native.Clear();
        noda.Clear();
        roundTrip.Profile.Should().Be(profile);
        roundTrip.AlignMode.Should().Be(AlignMode.Truncate);
        roundTrip.GetPoints().Should().Equal(expected);
        roundTrip[epoch.AddMinutes(1)].Should().Be(0);
        roundTrip.TryGetValue(epoch.AddHours(3072), out _).Should().BeFalse();
    }
}
