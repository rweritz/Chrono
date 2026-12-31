using FluentAssertions;
using NodaTime;
using NodaTime.Text;

namespace Aion.NodaTime.Test;

public class InstantAccessTest
{
    // Independent UTC boundaries on both sides of the Unix epoch. Weeks
    // straddle the epoch, and the calendar grids have variable month lengths.
    public static IEnumerable<object[]> Grids()
    {
        foreach (var profile in Enum.GetValues<TimeSeriesProfile>())
        foreach (var (granularity, start, end) in new[]
        {
            (Granularity.FiveMinutes, "1969-12-31T23:55:00Z", "1970-01-01T00:00:00Z"),
            (Granularity.QuaterHour, "1969-12-31T23:45:00Z", "1970-01-01T00:00:00Z"),
            (Granularity.HalfHour, "1969-12-31T23:30:00Z", "1970-01-01T00:00:00Z"),
            (Granularity.Hour, "1969-12-31T23:00:00Z", "1970-01-01T00:00:00Z"),
            (Granularity.HalfDay, "1969-12-31T12:00:00Z", "1970-01-01T00:00:00Z"),
            (Granularity.Day, "1969-12-31T00:00:00Z", "1970-01-01T00:00:00Z"),
            (Granularity.Week, "1969-12-29T00:00:00Z", "1970-01-05T00:00:00Z"),
            (Granularity.Month, "1968-02-01T00:00:00Z", "1968-03-01T00:00:00Z"),
            (Granularity.QuaterYear, "1969-10-01T00:00:00Z", "1970-01-01T00:00:00Z"),
            (Granularity.HalfYear, "1969-07-01T00:00:00Z", "1970-01-01T00:00:00Z"),
            (Granularity.Year, "1969-01-01T00:00:00Z", "1970-01-01T00:00:00Z")
        })
            yield return [profile, granularity, start, end];
    }

    [Theory]
    [MemberData(nameof(Grids))]
    public void KeysRespectAlignmentAndNativeViews(TimeSeriesProfile profile, Granularity granularity,
        string start, string end)
    {
        var first = InstantPattern.ExtendedIso.Parse(start).Value;
        var last = InstantPattern.ExtendedIso.Parse(end).Value;
        var inside = last.PlusTicks(-1);
        var strict = NodaTimeSeries<int>.Create(granularity, profile);
        strict[last] = 4;
        strict.SetSegment(first, last, 2);
        strict.Invoking(x => x.Set(inside, 3)).Should().Throw<ArgumentException>();
        strict.Invoking(x => x.Remove(inside)).Should().Throw<ArgumentException>();
        strict.Invoking(x => x.TryGetValue(inside, out _)).Should().Throw<ArgumentException>();
        strict.GetUtcPoints().Should().Equal(new NodaTimeSeriesPoint<int>(first, 2), new(last, 4));

        var series = NodaTimeSeries<int>.Create(granularity, new TimeSeriesOptions
            { Profile = profile });
        var native = series.AsDateTimeOffsetSeries();
        native[last.ToDateTimeOffset().ToOffset(TimeSpan.FromHours(-7))] = 7;
        series[inside.FloorTo(granularity)] = 3;
        series.MinDate.Should().Be(first);
        series.MaxDate.Should().Be(last);
        native[first.ToDateTimeOffset()].Should().Be(3);
        series[inside.FloorTo(granularity)].Should().Be(3);
        series.RemoveSegment(first.PlusTicks(1).FloorTo(granularity), last.PlusTicks(1).FloorTo(granularity));
        series.TryGetValue(inside.FloorTo(granularity), out _).Should().BeFalse();
        series.Invoking(x => x[inside.FloorTo(granularity)]).Should().Throw<KeyNotFoundException>();
        series.GetUtcPoints().Should().Equal(new NodaTimeSeriesPoint<int>(last, 7));
        series.Remove(last.PlusTicks(1).FloorTo(granularity)).Should().BeTrue();
        native.Count.Should().Be(0);
    }

    [Fact]
    public void IrregularKeysPreserveFractionalSecondsAcrossEpochAndRangeLimits()
    {
        var keys = new[] { NodaConstants.BclEpoch, NodaConstants.BclEpoch.PlusTicks(1),
            Instant.FromUnixTimeTicks(-10_000_001), Instant.FromUnixTimeTicks(-9_999_999),
            Instant.FromUnixTimeTicks(-1), NodaConstants.UnixEpoch, Instant.FromUnixTimeTicks(1),
            Instant.FromUnixTimeTicks(9_999_999), Instant.MaxValue.PlusNanoseconds(-99) };
        var series = NodaTimeSeries<int>.CreateIrregular();
        var native = series.AsDateTimeOffsetSeries();
        for (int i = keys.Length - 1; i >= 0; i--)
            series[keys[i]] = i;
        series.GetUtcPoints().Select(p => p.Timestamp).Should().Equal(keys);
        for (int i = 0; i < keys.Length; i++)
        {
            series[keys[i]].Should().Be(i);
            native[keys[i].ToDateTimeOffset()].Should().Be(i);
        }
        series.RemoveSegment(keys[1], keys[^1]);
        series.GetUtcPoints().Select(p => p.Timestamp).Should().Equal(keys[0], keys[^1]);
        series.Remove(keys[0]).Should().BeTrue();
        series.MinDate.Should().Be(keys[^1]);
    }

    [Fact]
    public void EveryFractionOfATickFailsBeforeAWriteOrRemoval()
    {
        var at = Instant.FromUnixTimeTicks(-1);
        var series = NodaTimeSeries<int>.CreateIrregular();
        series[at] = 7;
        var hour = at.FloorTo(Granularity.Hour);
        var hourly = NodaTimeSeries<int>.Create(Granularity.Hour);
        hourly[hour] = 4;
        for (int ns = 1; ns < NodaConstants.NanosecondsPerTick; ns++)
        {
            var invalid = at.PlusNanoseconds(ns);
            series.Invoking(x => x.Set(invalid, 5)).Should().Throw<ArgumentOutOfRangeException>();
            series.Invoking(x => x.RemoveSegment(at, invalid)).Should().Throw<ArgumentOutOfRangeException>();
            hourly.Invoking(x => x.HasCompleteCoverage(hour, invalid)).Should().Throw<ArgumentOutOfRangeException>();
            hourly.Invoking(x => x.Set(invalid, 9)).Should().Throw<ArgumentOutOfRangeException>();
            hourly.Invoking(x => x.TryGetValue(invalid, out _)).Should().Throw<ArgumentOutOfRangeException>();
        }
        series.GetUtcPoints().Should().Equal(new NodaTimeSeriesPoint<int>(at, 7));
        hourly.GetUtcPoints().Single().Value.Should().Be(4);
    }

    [Fact]
    public void RollbackAcrossMidnightUsesEarliestMidnightForAPartialFirstDay()
    {
        var zone = DateTimeZoneProviders.Tzdb["America/St_Johns"];
        // The clock moved back to the previous civil date one minute after midnight.
        var first = Instant.FromUtc(2009, 11, 1, 2, 45);
        var series = NodaTimeSeries<int>.Create(Granularity.QuaterHour);
        series.SetSegment(first, first + Duration.FromMinutes(75), 1);
        var plan = series.CreateAggregationPlan(Granularity.Day, zone);
        series.Sum(plan).GetUtcPoints().Single()
            .Should().Be(new NodaTimeSeriesPoint<int>(Instant.FromUtc(2009, 11, 1, 2, 30), 5));
    }

    [Theory]
    [InlineData(3, 28, 23, 23)]
    [InlineData(10, 24, 22, 25)]
    public void CalendarEditsFollowActualSuccessors(int month, int day, int hour, int hours)
    {
        var start = Instant.FromUtc(2026, month, day, hour, 0);
        var next = start + Duration.FromHours(hours);
        var zone = DateTimeZoneProviders.Tzdb["Europe/Berlin"];
        var input = NodaTimeSeries<int>.Create(Granularity.Hour);
        input.SetSegment(start, next, 1);
        var days = input.Sum(Granularity.Day, zone);
        days.Invoking(x => x.Set(start + Duration.FromDays(1), 7)).Should().Throw<ArgumentException>();
        days.Set(next, 9);
        days.SetSegment(start - Duration.FromDays(1), start, 8);
        days.GetUtcPoints().Select(p => p.Value).Should().Equal(8, hours, 9);
        days.AsDateTimeOffsetSeries()[next.ToDateTimeOffset()].Should().Be(9);
        days.IsContiguous.Should().BeTrue();
        days.MaxDate.Should().Be(next);
        days.Clear();
        days.Count.Should().Be(0);
    }
}
