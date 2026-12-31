using FluentAssertions;
using Xunit;
#if NODATIME
using Aion.NodaTime;
using NodaTime;
using Stamp = NodaTime.Instant;
#else
using Stamp = System.DateTimeOffset;
#endif

namespace Aion.Contracts;

public sealed class GenerationCalendarContractTest
{
#if NODATIME
    private static NodaTimeSeriesGeneratorBuilder<int> Berlin(Granularity granularity) =>
        NodaTimeSeriesGenerator.For<int>(granularity)
            .WithTimeZone(DateTimeZoneProviders.Tzdb["Europe/Berlin"]).Constant(0);
    private static Stamp At(DateTimeOffset utc) => Instant.FromDateTimeOffset(utc);
#else
    private static TimeSeriesGeneratorBuilder<int> Berlin(Granularity granularity) =>
        TimeSeriesGenerator.For<int>().WithGranularity(granularity)
            .WithTimeZone(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin")).Constant(0);
    private static Stamp At(DateTimeOffset utc) => utc;
#endif

    [Fact]
    public void UtcChoicesUseCanonicalGridForGeneratedDays()
    {
#if NODATIME
        var utc = DateTimeZone.Utc;
        var alias = DateTimeZoneProviders.Tzdb["Etc/UTC"];
#else
        var utc = TimeZoneInfo.Utc;
        var alias = TimeZoneInfo.FindSystemTimeZoneById("Etc/UTC");
#endif
        var series = Berlin(Granularity.Day).WithTimeZone(alias).DuringLocalMonth(2026, 3).Build();
        series.TimeZone.Should().BeSameAs(utc);
        series.CalendarId.Should().Be("UTC");
        series.CalendarVersion.Should().BeNull();
        series.Count.Should().Be(31);
        series.HasCompleteCoverage(At(new(2026, 3, 1, 0, 0, 0, TimeSpan.Zero)),
            At(new(2026, 4, 1, 0, 0, 0, TimeSpan.Zero))).Should().BeTrue();
    }

    [Theory]
    [InlineData(3, 28, 23, 29, 22, 23, 92)]
    [InlineData(3, 29, 22, 30, 22, 24, 96)]
    [InlineData(10, 24, 22, 25, 23, 25, 100)]
    public void LocalDayUsesElapsedSlotsAndAnExclusiveEnd(
        int month, int priorDay, int startHour, int day, int endHour, int hours, int quarters)
    {
        var start = new DateTimeOffset(2026, month, priorDay, startHour, 0, 0, TimeSpan.Zero);
        var end = new DateTimeOffset(2026, month, day, endHour, 0, 0, TimeSpan.Zero);
        var hourly = Berlin(Granularity.Hour).DuringLocalDay(new(2026, month, day)).Build();
        var quarterHourly = Berlin(Granularity.QuaterHour).DuringLocalDay(new(2026, month, day)).Build();

        hourly.CalendarId.Should().Be("Europe/Berlin");
        hourly.GetUtcPoints().Select(p => p.Timestamp).Should().Equal(
            Enumerable.Range(0, hours).Select(i => At(start.AddHours(i))));
        quarterHourly.GetUtcPoints().Select(p => p.Timestamp).Should().Equal(
            Enumerable.Range(0, quarters).Select(i => At(start.AddMinutes(i * 15))));
        hourly.HasCompleteCoverage(At(start), At(end)).Should().BeTrue();
        hourly.TryGetValue(At(end), out _).Should().BeFalse();
        hourly.Remove(At(start.AddHours(2))).Should().BeTrue();
        hourly.HasCompleteCoverage(At(start), At(end)).Should().BeFalse();
    }

    [Fact]
    public void RepeatedWallHourRetainsBothOffsets()
    {
        var series = Berlin(Granularity.Hour).DuringLocalDay(new(2026, 10, 25)).Build();
#if NODATIME
        var repeats = series.GetZonedPoints().Select(p => p.Timestamp).Where(t => t.Hour == 2).ToArray();
        repeats.Select(t => t.Offset.ToTimeSpan()).Should().Equal(TimeSpan.FromHours(2), TimeSpan.FromHours(1));
        repeats.Select(t => t.ToInstant()).Should().Equal(At(new(2026, 10, 25, 0, 0, 0, TimeSpan.Zero)),
            At(new(2026, 10, 25, 1, 0, 0, TimeSpan.Zero)));
        series.TimeZone.Should().BeSameAs(DateTimeZoneProviders.Tzdb["Europe/Berlin"]);
        series.CalendarVersion.Should().Be(DateTimeZoneProviders.Tzdb.VersionId);
#else
        var repeats = series.GetZonedPoints().Select(p => p.Timestamp).Where(t => t.Hour == 2).ToArray();
        repeats.Select(t => t.Offset).Should().Equal(TimeSpan.FromHours(2), TimeSpan.FromHours(1));
        repeats.Select(t => t.ToUniversalTime()).Should().Equal(new DateTimeOffset(2026, 10, 25, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 10, 25, 1, 0, 0, TimeSpan.Zero));
#endif
    }

    [Fact]
    public void CalendarWindowsFollowLocalMonthsAndLeapYears()
    {
        var march = Berlin(Granularity.Hour).DuringLocalMonth(2026, 3).Build();
        march.Count.Should().Be(743);
        march.MinDate.Should().Be(At(new(2026, 2, 28, 23, 0, 0, TimeSpan.Zero)));
        march.MaxDate.Should().Be(At(new(2026, 3, 31, 21, 0, 0, TimeSpan.Zero)));

        var leapYear = Berlin(Granularity.Day).DuringLocalYear(2024).Build();
        leapYear.Count.Should().Be(366);
        leapYear.TryGetValue(At(new(2024, 2, 28, 23, 0, 0, TimeSpan.Zero)), out _).Should().BeTrue();
        leapYear.TryGetValue(At(new(2024, 3, 31, 22, 0, 0, TimeSpan.Zero)), out _).Should().BeTrue();
        leapYear.HasCompleteCoverage(At(new(2023, 12, 31, 23, 0, 0, TimeSpan.Zero)),
            At(new(2024, 12, 31, 23, 0, 0, TimeSpan.Zero))).Should().BeTrue();
    }

    [Fact]
    public void LocalWindowsRejectStartAndCountInEitherOrder()
    {
        var hourly = Berlin(Granularity.Hour);
        var window = hourly.DuringLocalDay(new(2026, 1, 1));
        FluentActions.Invoking(() => window.WithCount(0)).Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => hourly.WithCount(0).DuringLocalDay(new(2026, 1, 1)))
            .Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => window.WithStart(At(DateTimeOffset.UnixEpoch))).Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => hourly.WithStart(At(DateTimeOffset.UnixEpoch)).DuringLocalYear(2026))
            .Should().Throw<InvalidOperationException>();
    }
}
