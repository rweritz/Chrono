using FluentAssertions;
using static Aion.Granularity;
#if NODATIME
using Aion.NodaTime;
using NodaTime;
using Grid = Aion.NodaTime.InstantExtensions;
using Zone = NodaTime.DateTimeZone;
using Stamp = NodaTime.Instant;
using Point = Aion.NodaTime.NodaTimeSeriesPoint<int>;
using Series = Aion.NodaTime.NodaTimeSeries<int>;
using DecimalSeries = Aion.NodaTime.NodaTimeSeries<decimal>;
using MathApi = Aion.NodaTime.NodaTimeSeriesMath;
#else
using Grid = Aion.GranularityGrid;
using Zone = System.TimeZoneInfo;
using Stamp = System.DateTimeOffset;
using Point = Aion.TimeSeriesPoint<int>;
using Series = Aion.TimeSeries<int>;
using DecimalSeries = Aion.TimeSeries<decimal>;
using MathApi = Aion.TimeSeriesMath;
#endif

namespace Aion.Contracts;

// Compile the same consumer scenarios against each public API. Only fixture
// construction depends on a provider. Expectations use explicit UTC offsets.
public class CalendarContractTest
{
#if NODATIME
    private static Zone Find(string id) => DateTimeZoneProviders.Tzdb[id];
    private static Stamp At(DateTimeOffset utc) => Instant.FromDateTimeOffset(utc);
#else
    private static Zone Find(string id) => TimeZoneInfo.FindSystemTimeZoneById(id);
    private static Stamp At(DateTimeOffset utc) => utc;
#endif

    private static readonly Zone Berlin = Find("Europe/Berlin");
    private static DateTimeOffset Utc(int month, int day, int hour = 0, int minute = 0) =>
        new(2026, month, day, hour, minute, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(Hour, TimeSeriesProfile.Performance)]
    [InlineData(Hour, TimeSeriesProfile.Balanced)]
    [InlineData(Hour, TimeSeriesProfile.MemoryEfficient)]
    [InlineData(NonStandard, TimeSeriesProfile.Performance)]
    public void ExplicitReadersPreserveObservationsAcrossBothBerlinClockChanges(
        Granularity granularity, TimeSeriesProfile profile)
    {
        var data = Series.Create(granularity, profile, timeZone: Berlin);
        var utc = data.GetUtcPoints();
        var zoned = data.GetZonedPoints();
        var expected = new[] { Utc(3, 29), Utc(3, 29, 1), Utc(10, 25), Utc(10, 25, 1) };
        if (granularity == NonStandard)
            expected = expected.Select(timestamp => timestamp.AddTicks(3)).ToArray();

        data[At(expected[3])] = 4;
        data[At(expected[1])] = 0;
        data[At(expected[0])] = 1;
        data[At(expected[2])] = 3;

        utc.Should().Equal(new Point(At(expected[0]), 1), new Point(At(expected[1]), 0),
            new Point(At(expected[2]), 3), new Point(At(expected[3]), 4));
        var local = zoned.ToArray();
        local.Select(point => point.Value).Should().Equal(1, 0, 3, 4);
        local.Select(point => point.Timestamp.Hour).Should().Equal(1, 3, 2, 2);
#if NODATIME
        local.Select(point => point.Timestamp.ToInstant()).Should().Equal(expected.Select(At));
        local.Select(point => point.Timestamp.Offset.Seconds).Should().Equal(3600, 7200, 7200, 3600);
        local.Should().OnlyContain(point => ReferenceEquals(point.Timestamp.Zone, Berlin));
#else
        utc.Should().OnlyContain(point => point.Timestamp.Offset == TimeSpan.Zero);
        local.Select(point => point.Timestamp.ToUniversalTime()).Should().Equal(expected);
        local.Select(point => point.Timestamp.Offset.TotalHours).Should().Equal(1, 2, 2, 1);
#endif
    }

    [Theory]
    [InlineData(TimeSeriesProfile.Performance)]
    [InlineData(TimeSeriesProfile.Balanced)]
    [InlineData(TimeSeriesProfile.MemoryEfficient)]
    public void EquivalentUtcZonesUseTheDefaultCalendarAndGrid(TimeSeriesProfile profile)
    {
        var plain = Series.Create(HalfDay, profile);
        var explicitUtc = Series.Create(HalfDay, profile, timeZone: Zone.Utc);
        var alias = Series.Create(HalfDay, profile, timeZone: Find("Etc/UTC"));
        var start = At(Utc(3, 28, 12));
        var end = At(Utc(4, 2));
        foreach (var series in new[] { plain, explicitUtc, alias })
        {
            series.SetSegment(start, end, 12);
            series.Optimize();
            series.TimeZone.Should().BeSameAs(Zone.Utc);
            series.CalendarVersion.Should().BeNull();
            series.CalendarId.Should().Be("UTC");
            series.GetStatistics().Should().Be(plain.GetStatistics());
            series.HasCompleteCoverage(start, end).Should().BeTrue();
            var utc = series.GetUtcPoints().First();
            var zoned = series.GetZonedPoints().First();
            utc.Should().Be(new Point(start, 12));
            zoned.Value.Should().Be(12);
#if NODATIME
            zoned.Timestamp.ToInstant().Should().Be(utc.Timestamp);
            zoned.Timestamp.Zone.Should().BeSameAs(DateTimeZone.Utc);
#else
            zoned.Timestamp.EqualsExact(start).Should().BeTrue();
            utc.Timestamp.EqualsExact(start).Should().BeTrue();
#endif
        }

        (plain + explicitUtc)[start].Should().Be(24);
        (plain - alias)[start].Should().Be(0);
        (alias * explicitUtc)[start].Should().Be(144);
        (alias / plain)[start].Should().Be(1);
    }

    [Fact]
    public void ExplicitUtcRollupMatchesTheDefaultAndStillRejectsRebucketing()
    {
        var source = Series.Create(Hour, TimeSeriesProfile.MemoryEfficient);
        source[At(Utc(3, 28, 23))] = 2;
        source[At(Utc(3, 29))] = 5;
        var alias = Find("Etc/UTC");
        var plan = source.CreateAggregationPlan(Day, alias);
        var days = source.Sum(plan);
        days.GetUtcPoints().Should().Equal(new Point(At(Utc(3, 28)), 2), new Point(At(Utc(3, 29)), 5));
        days.GetStatistics().Should().Be(source.Sum(Day).GetStatistics());
        days.TimeZone.Should().BeSameAs(Zone.Utc);
        days.CalendarId.Should().Be("UTC");
        plan.CalendarId.Should().Be("UTC");
        days.Sum(Month, alias).GetUtcPoints().Should().Equal(new Point(At(Utc(3, 1)), 7));
        days.Invoking(x => x.Sum(Month, Berlin)).Should().Throw<InvalidOperationException>();

        var berlin = source.Sum(Day, Berlin);
        berlin.Sum(Month).TimeZone.Should().BeSameAs(Berlin);
        berlin.Invoking(x => x.Sum(Month, alias)).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void IsAlignedChecksCanonicalUtcBoundaries()
    {
        var aligned = At(Utc(4, 1).ToOffset(TimeSpan.FromMinutes(345)));
        var inside = At(Utc(4, 1, 0, 37));
        Grid.IsAligned(aligned, Hour).Should().BeTrue();
        Grid.IsAligned(inside, Hour).Should().BeFalse();
        Grid.IsAligned(aligned, QuaterYear).Should().BeTrue();
        Grid.IsAligned(At(Utc(5, 1)), QuaterYear).Should().BeFalse();
        Grid.IsAligned(inside, NonStandard).Should().BeTrue();
    }

    [Fact]
    public void AddIntervalsMovesBetweenCanonicalUtcSlots()
    {
        var start = At(Utc(4, 1).ToOffset(TimeSpan.FromMinutes(345)));
        Grid.AddIntervals(start, Hour).Should().Be(At(Utc(4, 1, 1)));
        Grid.AddIntervals(start, Month, count: -2).Should().Be(At(Utc(2, 1)));
        Grid.AddIntervals(start, QuaterYear, count: 2).Should().Be(At(Utc(10, 1)));
        Grid.AddIntervals(At(Utc(1, 1)), Year, count: 1)
            .Should().Be(At(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero)));
        FluentActions.Invoking(() => Grid.AddIntervals(At(Utc(4, 1, 0, 37)), Hour))
            .Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => Grid.AddIntervals(start, NonStandard))
            .Should().Throw<NotSupportedException>();
    }

    [Theory]
    [InlineData(TimeSeriesProfile.Performance)]
    [InlineData(TimeSeriesProfile.Balanced)]
    [InlineData(TimeSeriesProfile.MemoryEfficient)]
    public void OffGridOperationsRejectEitherEndpointWithoutChangingData(TimeSeriesProfile profile)
    {
        var series = Series.Create(Hour, profile);
        var start = At(Utc(3, 28, 10));
        var inside = At(Utc(3, 28, 10, 37));
        var end = At(Utc(3, 28, 11));
        series[start] = 4;
        series.Invoking(x => x[inside]).Should().Throw<ArgumentException>();
        series.Invoking(x => x.TryGetValue(inside, out _)).Should().Throw<ArgumentException>();
        series.Invoking(x => x.Set(inside, 5)).Should().Throw<ArgumentException>();
        series.Invoking(x => x.Remove(inside)).Should().Throw<ArgumentException>();
        series.Invoking(x => x.SetSegment(start, inside, 5)).Should().Throw<ArgumentException>();
        series.Invoking(x => x.SetSegment(inside, end, 5)).Should().Throw<ArgumentException>();
        series.Invoking(x => x.RemoveSegment(start, inside)).Should().Throw<ArgumentException>();
        series.Invoking(x => x.RemoveSegment(inside, end)).Should().Throw<ArgumentException>();
        series.GetUtcPoints().Should().Equal(new Point(start, 4));

        var later = At(Utc(3, 28, 10, 59));
        series.Invoking(x => x.SetSegment(inside.FloorTo(Hour), later.FloorTo(Hour), 6))
            .Should().Throw<ArgumentOutOfRangeException>();
        series.Invoking(x => x.RemoveSegment(inside.FloorTo(Hour), later.FloorTo(Hour)))
            .Should().Throw<ArgumentOutOfRangeException>();
        series.GetUtcPoints().Should().Equal(new Point(start, 4));
        series[inside.FloorTo(Hour)] = 6;
        series[later.FloorTo(Hour)] = 7;
        series.GetUtcPoints().Should().Equal(new Point(start, 7));
    }

    [Fact]
    public void FloorToFindsCanonicalUtcStartsAcrossTheEpoch()
    {
        var before = At(DateTimeOffset.UnixEpoch.AddTicks(-1));
        before.FloorTo(Hour).Should().Be(At(DateTimeOffset.UnixEpoch.AddHours(-1)));
        before.FloorTo(Week).Should().Be(At(DateTimeOffset.UnixEpoch.AddDays(-3)));
        before.FloorTo(Month).Should().Be(At(DateTimeOffset.UnixEpoch.AddMonths(-1)));
        before.FloorTo(QuaterYear).Should().Be(At(DateTimeOffset.UnixEpoch.AddMonths(-3)));
        before.FloorTo(Year).Should().Be(At(DateTimeOffset.UnixEpoch.AddYears(-1)));
        FluentActions.Invoking(() => before.FloorTo(NonStandard)).Should().Throw<NotSupportedException>();
        FluentActions.Invoking(() => before.FloorTo((Granularity)999)).Should().Throw<NotSupportedException>();

        var utc = Utc(3, 28, 10, 37);
        var offset = utc.ToOffset(TimeSpan.FromMinutes(345));
        foreach (var period in Enum.GetValues<Granularity>().Where(p => p != NonStandard))
        {
            var floor = At(offset).FloorTo(period);
            var expected = utc.FloorTo(period);
            floor.Should().Be(At(expected));
            floor.FloorTo(period).Should().Be(floor);
            offset.FloorTo(period).Offset.Should().Be(TimeSpan.Zero);
            GranularityGrid.IsAligned(expected, period).Should().BeTrue();
            expected.Should().BeOnOrBefore(utc);
            GranularityGrid.AddIntervals(expected, period).Should().BeAfter(utc);
        }
    }

    [Theory]
    [InlineData(TimeSeriesProfile.Performance)]
    [InlineData(TimeSeriesProfile.Balanced)]
    [InlineData(TimeSeriesProfile.MemoryEfficient)]
    public void CoverageMatchesExplicitSlotsAfterRandomEdits(TimeSeriesProfile profile)
    {
        Stamp H(int index) => At(DateTimeOffset.UnixEpoch.AddHours(index - 2077));
        var series = Series.Create(Hour, profile);
        var model = new int?[8194];
        var random = new Random(122);
        for (int i = 0; i < 250; i++)
        {
            int from = random.Next(model.Length), to = random.Next(from + 1, model.Length + 1);
            int? value = random.Next(4) == 0 ? null : random.Next(3);
            if (value.HasValue)
                series.SetSegment(H(from), H(to), value.Value);
            else
                series.RemoveSegment(H(from), H(to));
            Array.Fill(model, value, from, to - from);

            int start = random.Next(model.Length), end = random.Next(start + 1, model.Length + 1);
            series.HasCompleteCoverage(H(start), H(end)).Should().Be(model[start..end].All(x => x.HasValue));
            if (i % 20 == 0)
            {
                series.Optimize();
                var changes = Enumerable.Range(0, model.Length)
                    .Where(j => model[j].HasValue && (j == 0 || model[j] != model[j - 1]))
                    .Select(j => new Point(H(j), model[j]!.Value));
                series.GetChangePoints().Should().Equal(changes);
            }
        }
    }

    [Theory]
    [InlineData(TimeSeriesProfile.Performance)]
    [InlineData(TimeSeriesProfile.Balanced)]
    [InlineData(TimeSeriesProfile.MemoryEfficient)]
    public void CoverageFollowsObservationsAcrossStorageProfiles(TimeSeriesProfile profile)
    {
        Stamp H(int index) => At(DateTimeOffset.UnixEpoch.AddHours(index));
        var series = Series.Create(Hour, profile);
        series.IsContiguous.Should().BeFalse();
        series.HasCompleteCoverage(H(0), H(1)).Should().BeFalse();
        var gaps = series.GetGaps();
        var changes = series.GetChangePoints();
        series.SetSegment(H(-2), H(4100), 0);
        series[H(1)] = 9;
        series[H(2)].Should().Be(0);
        series.IsContiguous.Should().BeTrue();
        series.HasCompleteCoverage(H(-2), H(4100)).Should().BeTrue();
        series.HasCompleteCoverage(H(-3), H(4100)).Should().BeFalse();
        series.HasCompleteCoverage(H(1), H(4101)).Should().BeFalse();
        series.RemoveSegment(H(63), H(65));
        series.Remove(H(4096));
        series[H(4102)] = 0;
        series.Optimize();
        series.IsContiguous.Should().BeFalse();
        gaps.Should().Equal((H(63), H(65)), (H(4096), H(4097)), (H(4100), H(4102)));
        changes.Should().Equal(new Point(H(-2), 0), new Point(H(1), 9), new Point(H(2), 0),
            new Point(H(65), 0), new Point(H(4097), 0), new Point(H(4102), 0));
        series.HasCompleteCoverage(H(0), H(63)).Should().BeTrue();
        series.HasCompleteCoverage(H(63), H(65)).Should().BeFalse();
        series.HasCompleteCoverage(H(62), H(66)).Should().BeFalse();
        series.HasCompleteCoverage(H(65), H(4096)).Should().BeTrue();
        series.HasCompleteCoverage(H(4102), H(4103)).Should().BeTrue();

        var other = Series.Create(Hour, profile);
        other[H(63)] = 1;
        (series + other).Count.Should().Be(0);
        MathApi.Add(series, other, MissingValuePolicy.UnionWithZero).IsContiguous.Should().BeFalse();
        series.Clear();
        series.Count.Should().Be(0);
        gaps.Should().BeEmpty();
        changes.Should().BeEmpty();
        series[H(5)] = 1;
        series.IsContiguous.Should().BeTrue();
        changes.Should().ContainSingle();
    }

    [Fact]
    public void CoverageUsesSegmentAlignmentAndRequiresARegularGrid()
    {
        var first = At(DateTimeOffset.UnixEpoch.AddMinutes(-1));
        var end = At(DateTimeOffset.UnixEpoch.AddMinutes(1));
        var series = Series.Create(Hour);
        series[first.FloorTo(Hour)] = 0;
        series.HasCompleteCoverage(first.FloorTo(Hour), end.FloorTo(Hour)).Should().BeTrue();
        series.Invoking(x => x.HasCompleteCoverage(end.FloorTo(Hour), first.FloorTo(Hour))).Should().Throw<ArgumentOutOfRangeException>();
        series.Invoking(x => x.HasCompleteCoverage(first.FloorTo(Hour), first.FloorTo(Hour))).Should().Throw<ArgumentOutOfRangeException>();
        Series.Create(Hour).Invoking(x => x.HasCompleteCoverage(first, end)).Should().Throw<ArgumentException>();
        var events = Series.CreateIrregular();
        FluentActions.Invoking(() => events.IsContiguous).Should().Throw<NotSupportedException>();
        events.Invoking(x => x.HasCompleteCoverage(first, end)).Should().Throw<NotSupportedException>();
        events.Invoking(x => x.GetGaps().ToArray()).Should().Throw<NotSupportedException>();
        events.Invoking(x => x.GetChangePoints().ToArray()).Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void LastRepresentableDayNeedsNoSuccessorForInspection()
    {
        var last = new DateTimeOffset(9999, 12, 31, 0, 0, 0, TimeSpan.Zero);
        var series = Series.Create(Day);
        series[At(last.AddDays(-2))] = 1;
        series[At(last)] = 1;
        series.GetGaps().Should().Equal((At(last.AddDays(-1)), At(last)));
        series[At(last.AddDays(-1))] = 1;
        series.IsContiguous.Should().BeTrue();
        series.GetChangePoints().Should().Equal(new Point(At(last.AddDays(-2)), 1));
    }

    [Fact]
    public void CoverageSkipsNonexistentCalendarDates()
    {
        var series = Series.Create(Day, timeZone: Find("Pacific/Apia"));
        var start = new DateTimeOffset(2011, 12, 29, 10, 0, 0, TimeSpan.Zero);
        series.SetSegment(At(start), At(start.AddDays(2)), 1);
        series.Count.Should().Be(2);
        series.IsContiguous.Should().BeTrue();
        series.HasCompleteCoverage(At(start), At(start.AddDays(2))).Should().BeTrue();
        series.HasCompleteCoverage(At(start), At(start.AddDays(3))).Should().BeFalse();
        series.GetGaps().Should().BeEmpty();
        series.GetChangePoints().Should().ContainSingle();
    }

    [Theory]
    [InlineData("Europe/Berlin", 2026, 3, 29, 1, 60, 120)]
    [InlineData("Europe/Berlin", 2026, 10, 25, 1, 120, 60)]
    [InlineData("Australia/Lord_Howe", 2026, 4, 4, 15, 660, 630)]
    [InlineData("Pacific/Apia", 2011, 12, 30, 10, -600, 840)]
    [InlineData("Asia/Kathmandu", 2026, 6, 1, 0, 345, 345)]
    [InlineData("Etc/GMT+7", 2026, 6, 1, 0, -420, -420)]
    public async Task SparseReadersKeepExactLocalClocks(string id, int year, int month, int day,
        int hour, int before, int after)
    {
        var zone = Find(id);
        var transition = new DateTimeOffset(year, month, day, hour, 0, 0, TimeSpan.Zero);
        var series = Series.CreateIrregular(timeZone: zone);
        DateTimeOffset[] dates = [transition.AddYears(-4), transition.AddTicks(-1), transition,
            transition.AddTicks(1), transition.AddYears(3)];
        foreach (var date in dates)
            series[At(date)] = 1;

        var readings = series.GetZonedPoints();
        void Check()
        {
#if NODATIME
            var points = readings.Select(p =>
            {
                p.Timestamp.Zone.Should().BeSameAs(zone);
                return p.Timestamp.ToDateTimeOffset();
            }).ToArray();
#else
            var points = readings.Select(p => p.Timestamp).ToArray();
#endif
            points.Should().HaveCount(dates.Length);
            for (int i = 0; i < dates.Length; i++)
            {
#if NODATIME
                var offset = zone.GetUtcOffset(At(dates[i])).ToTimeSpan();
#else
                var offset = zone.GetUtcOffset(dates[i]);
#endif
                if (i is 1 or 2 or 3)
                    offset.Should().Be(TimeSpan.FromMinutes(i == 1 ? before : after));
                points[i].Offset.Should().Be(offset);
                points[i].DateTime.Should().Be(dates[i].UtcDateTime.Add(offset));
            }
        }

        await Task.WhenAll(Task.Run(Check), Task.Run(Check));
    }

    [Theory]
    [InlineData(3, 27, 23, 24)]
    [InlineData(3, 28, 23, 23)]
    [InlineData(3, 29, 22, 24)]
    [InlineData(10, 24, 22, 25)]
    [InlineData(10, 25, 23, 24)]
    public void CompleteBerlinDay(int month, int day, int hour, int hours)
    {
        var start = Utc(month, day, hour);
        var end = start.AddHours(hours);
        var input = Series.Create(Hour);
        input.SetSegment(At(start), At(end), 1);
        var explicitZone = input.Sum(Day, Berlin);
        explicitZone.GetUtcPoints().Should().ContainSingle().Which.Should().Be(new Point(At(start), hours));
        var zoned = Series.Create(Hour, timeZone: Berlin);
        zoned.SetSegment(At(start), At(end), 1);
        var daily = zoned.Sum(Day);
        daily.TimeZone.Should().BeSameAs(Berlin);
        daily.GetUtcPoints().Should().Equal(explicitZone.GetUtcPoints());
        zoned.Count(Day)[At(start)].Should().Be(hours);
        input.TimeZone.Should().BeSameAs(Zone.Utc);
        input.CalendarId.Should().Be("UTC");
#if NODATIME
        var local = daily.GetZonedPoints().Single().Timestamp.ToDateTimeOffset();
        explicitZone.GetZonedPoints().Should().Equal(daily.GetZonedPoints());
#else
        var local = daily.GetZonedPoints().Single().Timestamp;
        explicitZone.GetZonedPoints().Single().Timestamp.EqualsExact(local).Should().BeTrue();
        daily.GetUtcPoints().Single().Timestamp.EqualsExact(start).Should().BeTrue();
#endif
        local.DateTime.Should().Be(start.Date.AddDays(1));
        local.Offset.Should().Be(TimeSpan.FromHours(24 - hour));
        local.UtcTicks.Should().Be(start.UtcTicks);
        input.Count(Day, Berlin)[At(start)].Should().Be(hours);
        input.Average(Day, Berlin)[At(start)].Should().Be(1);

        var quarters = Series.Create(QuaterHour);
        quarters.SetSegment(At(start), At(end), 1);
        var plan = quarters.CreateAggregationPlan(Day, Berlin);
        quarters.Count(plan)[At(start)].Should().Be(hours * 4);
        quarters.Set(At(start.AddMinutes(15)), 0);
        quarters.Sum(Day, Berlin)[At(start)].Should().Be(hours * 4 - 1);
    }

    [Fact]
    public void FirstLocalNoonCanStartAtTheUtcEpochOfYearOne()
    {
        var source = Series.CreateIrregular(timeZone: Find("Etc/GMT+12"));
        var first = DateTimeOffset.MinValue;
        source[At(first.AddMinutes(30))] = 1;
        source[At(first.AddHours(12))] = 2;
        var halves = source.Sum(HalfDay);
        halves[At(first)].Should().Be(1);
        halves[At(first.AddHours(12))].Should().Be(2);
        halves.GetValues().Should().Equal(1, 2);
    }

    [Theory]
    [InlineData(HalfDay)]
    [InlineData(Day)]
    [InlineData(Month)]
    [InlineData(Year)]
    public void FinalLocalMidnightStillHasAUsableUtcKey(Granularity granularity)
    {
        var zone = Find("Etc/GMT-1"); // Fixed UTC+01
        var midnight = new DateTimeOffset(9999, 12, 31, 23, 0, 0, TimeSpan.Zero);
        var source = Series.CreateIrregular(timeZone: zone);
        source[At(midnight.AddMinutes(-30))] = 1;
        source[At(midnight.AddMinutes(30))] = 2;
        var result = source.Sum(granularity);
        result.GetValues().Should().Equal(1, 2);
        result[At(midnight)].Should().Be(2);
        result[At(midnight)] = 3;
        source.Remove(At(midnight.AddMinutes(-30)));
        source.Sum(source.CreateAggregationPlan(granularity))[At(midnight)].Should().Be(2);
#if NODATIME
        result.MaxDate.Should().Be(At(midnight));
        result.GetRuns().Last().EndExclusive.Should().BeNull();
#else
        result.GetUtcPoints().Last().Timestamp.EqualsExact(midnight).Should().BeTrue();
        result.Invoking(x => x.MaxDate).Should().Throw<ArgumentException>();
#endif
    }

    [Fact]
    public void LocalDayWritesAndCoverageFollowRealMidnights()
    {
        var first = At(Utc(3, 28, 23));
        var second = At(Utc(3, 29, 22));
        var third = At(Utc(3, 30, 22));
        var options = new TimeSeriesOptions { Profile = TimeSeriesProfile.Balanced, Capacity = 2 };
        var days = Series.Create(Day, options, timeZone: Berlin);
        days.SetSegment(first, third, 2);
        days.GetValues().Should().Equal(2, 2);
        days[second].Should().Be(2);
        days.Profile.Should().Be(options.Profile);
        days.Invoking(x => x.Set(At(Utc(3, 29)), 4)).Should().Throw<ArgumentException>();
        days.Invoking(x => x.Remove(At(Utc(3, 29, 23)))).Should().Throw<ArgumentException>();
        days.RemoveSegment(first, second);
        days.GetUtcPoints().Should().Equal(new Point(second, 2));

        days[first] = 2;
        days[third] = 4;
        days.HasCompleteCoverage(first, third).Should().BeTrue();
        days.IsContiguous.Should().BeTrue();
        days.GetChangePoints().Should().Equal(new Point(first, 2), new Point(third, 4));
        days.Sum(Month).GetValues().Single().Should().Be(8);
        days.Remove(second);
        days.GetGaps().Should().Equal((second, third));
        days.HasCompleteCoverage(first, third).Should().BeFalse();
    }

    [Fact]
    public void ZonedIrregularKeysRemainExactThroughArithmeticAndClear()
    {
        var start = Utc(3, 28, 23);
        var first = At(start.AddTicks(-1));
        var last = At(start.AddTicks(3));
        var series = Series.CreateIrregular(capacity: 3, timeZone: Berlin);
        var values = series.GetValues();
        series[last] = 5;
        series[first] = 0;
        series.TryGetValue(At(start), out _).Should().BeFalse();
        values.Should().Equal(0, 5);
        var sums = (series + series) * 2;
        sums.Granularity.Should().Be(NonStandard);
        sums.GetUtcPoints().Should().Equal(new Point(first, 0), new Point(last, 20));
        sums.TimeZone.Should().BeSameAs(Berlin);
        sums.Sum(sums.CreateAggregationPlan(Day)).GetValues().Should().Equal(0, 20);
        sums.Invoking(x => x.GetRuns().ToList()).Should().Throw<NotSupportedException>();
        series.RemoveSegment(first, last);
        values.Should().Equal(5);
        series.Clear();
        values.Should().BeEmpty();
        series.TimeZone.Should().BeSameAs(Berlin);
        series.Invoking(x => x.MinDate).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void RepeatedHourIsTwoReadingsAndTheExclusiveEndStartsAnotherBucket()
    {
        var start = At(Utc(10, 24, 22));
        var end = At(Utc(10, 25, 23));
        var input = DecimalSeries.Create(Hour);
        input.SetSegment(start, end, 1);
        input[At(Utc(10, 25))] = 4;
        input[At(Utc(10, 25, 1))] = 8;
        input[end] = 100;
        var plan = input.CreateAggregationPlan(Day, Berlin);
        input.Sum(plan)[start].Should().Be(35);
        input.Sum(plan)[end].Should().Be(100);
        input.Count(plan)[start].Should().Be(25);
        input.Average(plan)[start].Should().Be(35m / 25);
        input.Remove(At(Utc(10, 25, 1))).Should().BeTrue();
        input.Count(plan)[start].Should().Be(24);
        input.Average(plan)[start].Should().Be(27m / 24);
        input.Sum(Hour, Berlin).Sum(Day)[start].Should().Be(27);
    }

    [Theory]
    [InlineData(2, 28, 23, 743)]
    [InlineData(9, 30, 22, 745)]
    public void MonthMatchesDailyRollupAcrossOffsetChanges(int month, int day, int hour, int hours)
    {
        var start = Utc(month, day, hour);
        foreach (var profile in Enum.GetValues<TimeSeriesProfile>())
        {
            var zoned = Series.Create(Hour, profile, timeZone: Berlin);
            zoned.SetSegment(At(start), At(start.AddHours(hours)), 1);
            var expected = new Point(At(start), hours);
            zoned.Sum(Month).GetUtcPoints().Single().Should().Be(expected);
            zoned.Sum(zoned.CreateAggregationPlan(Month)).GetUtcPoints().Single().Should().Be(expected);
            zoned.Sum(Day).Sum(Month).GetUtcPoints().Single().Should().Be(expected);
        }

        var input = Series.Create(Hour, TimeSeriesProfile.MemoryEfficient);
        input.SetSegment(At(start), At(start.AddHours(hours)), 1);
        var days = input.Sum(Day, Berlin);
        days.Count.Should().Be(31);
        days.CalendarId.Should().Be("Europe/Berlin");
        days.Granularity.Should().Be(Day);
        days.Sum(Month).GetUtcPoints().Should().ContainSingle().Which.Should().Be(new Point(At(start), hours));
        input.Sum(Month, Berlin).GetUtcPoints().Should().Equal(days.Sum(Month).GetUtcPoints());
        ((days + days) * 2).Sum(Month)[At(start)].Should().Be(4 * hours);
        days.Invoking(x => x.Sum(Month, Find("Asia/Tokyo"))).Should().Throw<InvalidOperationException>();
        days.Invoking(x => x.Sum(Hour)).Should().Throw<InvalidOperationException>();
        days.Invoking(x => x.Set(At(start.AddHours(1)), 4)).Should().Throw<ArgumentException>();
    }

    // Specify the civil transition rules rather than asking either zone
    // implementation for the expected offset or date.
    public static IEnumerable<object[]> Transitions()
    {
        foreach (var year in Enumerable.Range(2015, 21))
        foreach (var profile in Enum.GetValues<TimeSeriesProfile>())
        foreach (var (zone, month, sunday, before, after) in new[]
        {
            ("Europe/Berlin", 3, -1, 60, 120), ("Europe/Berlin", 10, -1, 120, 60),
            ("Europe/London", 3, -1, 0, 60), ("Europe/London", 10, -1, 60, 0),
            ("America/New_York", 3, 2, -300, -240), ("America/New_York", 11, 1, -240, -300),
            ("America/Los_Angeles", 3, 2, -480, -420), ("America/Los_Angeles", 11, 1, -420, -480),
            ("Australia/Lord_Howe", 4, 1, 660, 630), ("Australia/Lord_Howe", 10, 1, 630, 660),
            ("Pacific/Chatham", 4, 1, 825, 765), ("Pacific/Chatham", 9, -1, 765, 825)
        })
        {
            var date = new DateTimeOffset(year, month, 1, 0, 0, 0, TimeSpan.Zero);
            if (sunday == -1)
            {
                date = date.AddMonths(1).AddDays(-1);
                date = date.AddDays(-(int)date.DayOfWeek);
            }
            else
                date = date.AddDays((7 - (int)date.DayOfWeek) % 7 + (sunday - 1) * 7);
            yield return [zone, date.AddMinutes(-before), (1440 + before - after) / 15, profile];
        }
    }

    [Theory]
    [MemberData(nameof(Transitions))]
    public void QuarterHourTransitionWindows(string id, DateTimeOffset start, int slots, TimeSeriesProfile profile)
    {
        var zone = Find(id);
        var end = start.AddMinutes(slots * 15);
        var input = Series.Create(QuaterHour, profile);
        input.SetSegment(At(start), At(end), 1);
        input[At(end)] = 9;
        input[At(start.AddMinutes(-15))] = 7;

        var plan = input.CreateAggregationPlan(Day, zone);
        var days = input.Sum(plan);
        days.GetUtcPoints().Select(p => p.Timestamp).Should().Equal(At(start.AddDays(-1)), At(start), At(end));
        days.GetUtcPoints().Select(p => p.Value).Should().Equal(7, slots, 9);
        input.Sum(Day, zone).GetUtcPoints().Should().Equal(days.GetUtcPoints());
        input.Count(plan)[At(start)].Should().Be(slots);
        input.Average(plan)[At(start)].Should().Be(1);
        var half = input.Sum(HalfDay, zone);
        half[At(start)].Should().Be(slots - 48);
        half[At(end.AddHours(-12))].Should().Be(48);

        input.Remove(At(start.AddHours(4)));
        input[At(start.AddHours(5))] = 0;
        input.Sum(plan)[At(start)].Should().Be(slots - 2);
        input.Count(plan)[At(start)].Should().Be(slots - 1);
        input.Min(plan)[At(start)].Should().Be(0);
        input.Max(plan)[At(start)].Should().Be(1);
    }

    [Theory]
    [InlineData("America/Sao_Paulo", 2018, 11, 4, 3, 23)] // missing midnight
    [InlineData("America/Havana", 2020, 11, 1, 4, 25)]    // repeated midnight
    [InlineData("Pacific/Apia", 2011, 12, 29, 10, 24)]   // Dec 30 skipped
    [InlineData("Pacific/Apia", 2011, 12, 30, 10, 24)]   // local Dec 31
    public void MidnightAndSkippedDates(string id, int year, int month, int day, int hour, int hours)
    {
        var start = new DateTimeOffset(year, month, day, hour, 0, 0, TimeSpan.Zero);
        var end = start.AddHours(hours);
        var series = Series.CreateIrregular();
        series[At(start)] = 2;
        series[At(end.AddTicks(-1))] = 3;
        series[At(end)] = 5;
        var zone = Find(id);
        var result = series.Sum(Day, zone);
        var direct = Series.Create(Day, timeZone: zone);
        direct.SetSegment(At(start), At(end), 5);
        direct.GetUtcPoints().Should().Equal(new Point(At(start), 5));
        result.GetUtcPoints().Select(p => p.Timestamp).Should().Equal(At(start), At(end));
        result.GetUtcPoints().Select(p => p.Value).Should().Equal(5, 5);
        result.GetRuns().Should().ContainSingle();
        result.Remove(At(start)).Should().BeTrue();
        result.SetSegment(At(start), At(end), 6);
        result.Count.Should().Be(2);
        result[At(start)].Should().Be(6);
    }

    [Fact]
    public void FractionalOffsetCeilsSlotThresholdsAndOmitsEmptyDays()
    {
        var series = Series.Create(Hour);
        series[At(Utc(3, 1, 18))] = 1;
        series[At(Utc(3, 1, 19))] = 2;
        series[At(Utc(3, 5, 19))] = 3;
        var zone = Find("Asia/Kathmandu");
        var result = series.Sum(Day, zone);
#if NODATIME
        var local = result.GetZonedPoints().First().Timestamp.ToDateTimeOffset();
#else
        var local = result.MinDate;
#endif
        local.Offset.Should().Be(TimeSpan.FromMinutes(345));
        local.DateTime.Should().Be(new DateTime(2026, 3, 1));
        result.GetUtcPoints().Select(p => p.Timestamp).Should().Equal(
            At(Utc(2, 28, 18, 15)), At(Utc(3, 1, 18, 15)), At(Utc(3, 5, 18, 15)));
        result.GetUtcPoints().Select(p => p.Value).Should().Equal(1, 2, 3);
        series.Sum(Hour, zone).GetUtcPoints().Should().Equal(series.GetUtcPoints());
    }

    [Theory]
    [InlineData(Week, 3, 22, 23, 167)]
    [InlineData(Month, 2, 28, 23, 743)]
    [InlineData(QuaterYear, 3, 31, 22, 2184)]
    [InlineData(HalfYear, 6, 30, 22, 4417)]
    [InlineData(Year, 12, 31, 23, 8760)]
    public void LargerBucketsFollowLocalCalendar(Granularity target, int month, int day, int hour, int hours)
    {
        var start = Utc(month, day, hour);
        if (target == Year)
            start = start.AddYears(-1);
        var end = start.AddHours(hours);
        var series = Series.Create(Hour);
        series.SetSegment(At(start), At(end), 1);
        series[At(end)] = 99;
        var sums = series.Sum(target, Berlin);
        sums.GetUtcPoints().Select(p => p.Timestamp).Should().Equal(At(start), At(end));
        sums.GetUtcPoints().Select(p => p.Value).Should().Equal(hours, 99);
    }

    [Fact]
    public void ALocalPlanCannotReassignAnExistingUtcDailyTotal()
    {
        var input = Series.Create(Hour);
        input.SetSegment(At(Utc(3, 29)), At(Utc(3, 30)), 1);
        var utc = input.Sum(Day);
        var observations = Series.Create(Day);
        observations[At(Utc(3, 29))] = 24;
        var local = observations.CreateAggregationPlan(Month, Berlin);
        observations.Sum(local).Count.Should().Be(1);
        utc.Invoking(x => x.Sum(Month, Berlin)).Should().Throw<InvalidOperationException>();
        (utc * 2).Invoking(x => x.Sum(local)).Should().Throw<InvalidOperationException>();
        (observations + utc).Invoking(x => x.Sum(local)).Should().Throw<InvalidOperationException>();
        utc.Sum(Month).GetValues().Single().Should().Be(24);
    }

    [Theory]
    [InlineData(TimeSeriesProfile.Performance)]
    [InlineData(TimeSeriesProfile.Balanced)]
    [InlineData(TimeSeriesProfile.MemoryEfficient)]
    public void FlooringExpansionAndSparseArithmeticUseTheSameContract(TimeSeriesProfile profile)
    {
        var series = Series.Create(Hour, new TimeSeriesOptions { Profile = profile });
        var start = Utc(3, 28, 23);
        series[At(start.AddHours(1000))] = 5;
        series[At(start.AddMinutes(59)).FloorTo(Hour)] = 0;
        series[At(start.AddHours(-1000))] = 6;
        series.MinDate.Should().Be(At(start.AddHours(-1000)));
        series.MaxDate.Should().Be(At(start.AddHours(1000)));
        series.TryGetValue(At(start), out var zero).Should().BeTrue();
        zero.Should().Be(0);
        series.TryGetValue(At(start.AddHours(1)), out _).Should().BeFalse();
        var other = Series.Create(Hour);
        other[At(start)] = 2;
        (series + other).GetValues().Single().Should().Be(2);
        MathApi.Add(series, other, MissingValuePolicy.UnionWithZero).GetValues().Should().Equal(6, 2, 5);
        series.Invoking(x => MathApi.Add(x, other, MissingValuePolicy.Throw)).Should().Throw<InvalidOperationException>();
        other.Invoking(x => x.Set(At(start.AddTicks(1)), 4)).Should().Throw<ArgumentException>();
        series.IsContiguous.Should().BeFalse();
    }

    private struct Range : IAggregator<int, int>
    {
        private int _min, _max;
        public void Reset() => (_min, _max) = (int.MaxValue, int.MinValue);
        public void Add(int value) => (_min, _max) = (Math.Min(_min, value), Math.Max(_max, value));
        public int Complete(int count) => _max - _min;
    }

    [Fact]
    public async Task ReusePlanAcrossNumericTypesSparseDistributionsAndConcurrentReaders()
    {
        var first = At(Utc(3, 28, 23));
        var last = At(Utc(3, 29, 22));
        var a = Series.CreateIrregular();
        a[last] = 2;
        a[first] = 0;
        a[At(Utc(3, 29))] = 5;
        var plan = a.CreateAggregationPlan(Day, Berlin);
        a.Aggregate<int, int, Range>(plan)[first].Should().Be(5);
        a.Invoking(x => x.Resample(plan)).Should().Throw<InvalidOperationException>();
        await Task.WhenAll(Enumerable.Range(1, 16).Select(i => Task.Run(() =>
        {
            var b = DecimalSeries.CreateIrregular();
            b[first] = i;
            b[last] = 9;
            b.Resample(plan)[first].Should().Be(i);
            b[At(Utc(3, 29, 2))] = 4;
            b[At(Utc(3, 29, 7))] = 1;
            b.Sum(plan)[first].Should().Be(i + 5);
            b.Count(plan)[first].Should().Be(3);
            b.Average(plan)[first].Should().Be((i + 5m) / 3);
            b.Sum(plan)[last].Should().Be(9);
        })));
    }

    [Fact]
    public void PlansCheckBothEndsGranularityAndCalendar()
    {
        var a = Series.Create(Hour);
        var empty = a.CreateAggregationPlan(Day, Berlin);
        a.Sum(empty).Count.Should().Be(0);
        var start = At(Utc(3, 28, 23));
        var end = At(Utc(3, 29, 22));
        a[start] = 1;
        a[end] = 2;
        var plan = a.CreateAggregationPlan(Day, Berlin);
        a.Invoking(x => x.Sum(empty)).Should().Throw<InvalidOperationException>();
        foreach (var other in new[] { Series.Create(QuaterHour), Series.Create(HalfHour) })
        {
            other[start] = 1;
            other[end] = 2;
            other.Invoking(x => x.Sum(plan)).Should().Throw<InvalidOperationException>();
        }

        var berlin = a.Sum(plan);
        var london = a.Sum(Day, Find("Europe/London"));
        var month = berlin.CreateAggregationPlan(Month);
        london.Invoking(x => x.Sum(month)).Should().Throw<InvalidOperationException>();
        berlin.Invoking(x => MathApi.Add(x, london)).Should().Throw<InvalidOperationException>();
        a.Remove(start);
        a.Invoking(x => x.Sum(plan)).Should().Throw<InvalidOperationException>();
        a[start] = 1;
        a[At(Utc(4, 1))] = 2;
        a.Invoking(x => x.Sum(plan)).Should().Throw<InvalidOperationException>();
    }
}
