using FluentAssertions;

namespace Chrono.TimeSeries.Test;

public class NativeCalendarTest
{
    [Fact]
    public void SameNameAndWinterBoundariesCannotHideDifferentSummerRules()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
        var fixedZone = TimeZoneInfo.CreateCustomTimeZone(zone.Id, TimeSpan.FromHours(1), zone.Id, zone.Id);
        var source = TimeSeries<int>.Create(Granularity.Hour);
        source[DateTimeOffset.UnixEpoch] = 4;
        var a = source.Sum(Granularity.Day, zone);
        var b = source.Sum(Granularity.Day, fixedZone);
        a.GetPoints().Should().Equal(b.GetPoints());
        var plan = a.CreateAggregationPlan(Granularity.Month);
        b.Invoking(x => x.Sum(plan)).Should().Throw<InvalidOperationException>();
        b.Invoking(x => TimeSeriesMath.Add(x, a)).Should().Throw<InvalidOperationException>();
        a.Invoking(x => x.Sum(Granularity.Month, fixedZone)).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void GapStraddlingMidnightUsesFirstValidInstant()
    {
        // A 45-minute forward transition at 23:45 makes 00:30 the first valid time.
        var start = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 23, 45, 0), 3, 10);
        var end = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 3, 0, 0), 11, 10);
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new DateTime(2026, 1, 1),
            new DateTime(2026, 12, 31), TimeSpan.FromMinutes(45), start, end);
        var zone = TimeZoneInfo.CreateCustomTimeZone("midnight", TimeSpan.Zero, "Test", "Test", "Summer", [rule]);
        var at = new DateTimeOffset(2026, 3, 10, 23, 45, 0, TimeSpan.Zero);
        var series = TimeSeries<int>.CreateIrregular();
        series[at.AddTicks(-1)] = 1;
        series[at] = 2;
        series[at.AddMinutes(15)] = 3;
        var days = series.Sum(Granularity.Day, zone);
        days.Count.Should().Be(2);
        days[at].Should().Be(5);
        days.GetRuns().Last().EndExclusive.Should().Be(at.AddHours(23.5));
    }

    [Fact]
    public void GranularityPreservesTheWireValuesAndSpellings()
    {
        Enum.GetNames<Granularity>().Should().Equal("NonStandard", "FiveMinutes", "QuaterHour",
            "HalfHour", "Hour", "HalfDay", "Day", "Week", "Month", "QuaterYear", "HalfYear", "Year");
        Enum.GetValues<Granularity>().Select(x => (int)x).Should().Equal(Enumerable.Range(0, 12));
        typeof(Granularity).Assembly.GetType("Chrono.TimeSeries.Period").Should().BeNull();
    }
}
