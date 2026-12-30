using FluentAssertions;

namespace Chrono.TimeSeries.Test;

public class NativeCalendarTest
{
    [Fact]
    public void SameIdReadersRespectShortFloatingRulesAndBaseOffsetChanges()
    {
        var clock = new DateTime(1, 1, 1, 0, 15, 0);
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            new DateTime(2026, 4, 1), new DateTime(2026, 10, 31), TimeSpan.FromMinutes(30),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(clock, 5, 5, DayOfWeek.Sunday),
            TimeZoneInfo.TransitionTime.CreateFloatingDateRule(clock, 6, 1, DayOfWeek.Monday),
            TimeSpan.FromMinutes(15));
        var changing = TimeZoneInfo.CreateCustomTimeZone("shared", TimeSpan.Zero, "A", "A", "DST", [rule]);
        var fixedZone = TimeZoneInfo.CreateCustomTimeZone("shared", TimeSpan.Zero, "B", "B");
        foreach (var zone in new[] { changing, fixedZone })
        {
            var series = TimeSeries<int>.CreateIrregular(timeZone: zone);
            var first = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
            for (int i = 0; i < 365 * 24; i++)
                series[first.AddHours(i)] = i;
            foreach (var point in series)
            {
                var utc = first.AddHours(point.Value);
                var offset = zone.GetUtcOffset(utc);
                point.Timestamp.Offset.Should().Be(offset);
                point.Timestamp.DateTime.Should().Be(utc.UtcDateTime.Add(offset));
            }
        }
    }

    [Fact]
    public void SpringSkipsAnHourAndProjectsBothEndsOfARun()
    {
        var berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
        var start = new DateTimeOffset(2026, 3, 29, 0, 0, 0, TimeSpan.Zero);
        var series = TimeSeries<int>.Create(Granularity.Hour, timeZone: berlin);
        series.SetSegment(start, start.AddHours(2), 1);
        series.Select(p => p.Timestamp.Hour).Should().Equal(1, 3);
        series.GetUtcPoints().Select(p => p.Timestamp.Offset).Should().OnlyContain(o => o == TimeSpan.Zero);
        var run = series.GetRuns().Single();
        run.StartInclusive.EqualsExact(start.ToOffset(TimeSpan.FromHours(1))).Should().BeTrue();
        run.EndExclusive!.Value.EqualsExact(start.AddHours(2).ToOffset(TimeSpan.FromHours(2))).Should().BeTrue();
        var view = series.WithMetadata("Berlin");
        view.TimeZone.Should().BeSameAs(berlin);
        view.GetUtcPoints().Should().Equal(series.GetUtcPoints());
        view.GetValues().Should().Equal(1, 1);
    }

    [Fact]
    public void AutumnRepeatedHourHasTwoEditableInstantsAndTwoOffsets()
    {
        var berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
        var first = new DateTimeOffset(2026, 10, 25, 2, 0, 0, TimeSpan.FromHours(2));
        var last = new DateTimeOffset(first.DateTime, TimeSpan.FromHours(1));
        var series = new StepwiseTimeSeries<int>(Granularity.Hour, first, last, 0, timeZone: berlin);
        IReadOnlyStepwiseTimeSeries<int> view = series;
        series[first.ToUniversalTime()] = 3;
        series[last] = 4;
        view[first].Should().Be(3);
        view[last.ToUniversalTime()].Should().Be(4);
        view.LogicalRangeStart.EqualsExact(first).Should().BeTrue();
        view.LogicalRangeEnd.EqualsExact(last).Should().BeTrue();
        view.GetValues().Should().Equal(3, 4);
        view.GetUtcPoints().Select(p => p.Timestamp.Hour).Should().Equal(0, 1);
        view.GetChangePoints().Select(p => p.Timestamp.Hour).Should().Equal(2, 2);
        view.GetChangePoints().Select(p => p.Timestamp.Offset).Should().Equal(first.Offset, last.Offset);
    }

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
