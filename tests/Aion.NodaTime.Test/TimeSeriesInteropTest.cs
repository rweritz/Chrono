using FluentAssertions;
using NodaTime;

namespace Aion.NodaTime.Test;

public class TimeSeriesInteropTest
{
    private static readonly Instant _epoch = NodaConstants.UnixEpoch;
    private static readonly DateTimeOffset _nativeEpoch = DateTimeOffset.UnixEpoch;

    [Theory]
    [InlineData(Granularity.Hour)]
    [InlineData(Granularity.NonStandard)]
    public void MetadataAndLiveViewsExposeTheSourceGranularity(Granularity granularity)
    {
        var series = TimeSeries<int>.Create(granularity: granularity);
        var metadata = series.WithMetadata("meter");
        IReadOnlyTimeSeries<int> native = metadata;
        IReadOnlyNodaTimeSeries<int> noda = native.AsNodaTimeSeries();
        var roundTrip = noda.AsDateTimeOffsetSeries();

        series[_nativeEpoch] = 4;
        series.Granularity.Should().Be(granularity);
        metadata.Granularity.Should().Be(granularity);
        native.Granularity.Should().Be(granularity);
        noda.Granularity.Should().Be(granularity);
        roundTrip.Granularity.Should().Be(granularity);
        noda[_epoch].Should().Be(4);
        roundTrip[_nativeEpoch].Should().Be(4);
    }

    [Fact]
    public void DailyViewsExposeTheSameGranularityInBothDirections()
    {
        var series = NodaTimeSeries<int>.Create(granularity: Granularity.Day);
        IReadOnlyNodaTimeSeries<int> noda = series;
        var native = noda.AsDateTimeOffsetSeries();
        series.Granularity.Should().Be(Granularity.Day);
        series.AsDateTimeOffsetSeries().Granularity.Should().Be(Granularity.Day);
        native.Granularity.Should().Be(Granularity.Day);
        native.AsNodaTimeSeries().Granularity.Should().Be(Granularity.Day);
    }

    [Fact]
    public void NativeViewAndSnapshotKeepOffsetsAcrossSkippedDate()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Pacific/Apia");
        var first = new DateTimeOffset(2011, 12, 30, 9, 0, 0, TimeSpan.Zero);
        var source = TimeSeries<int>.Create(Granularity.Hour, timeZone: zone);
        source.SetSegment(first, first.AddHours(2), 1);
        var view = source.AsNodaTimeSeries();
        var copy = source.ToNodaTimeSeries();
        var live = view.GetZonedPoints();
        source[first] = 9;
        live.Select(p => p.Value).Should().Equal(9, 1);
        copy.GetValues().Should().Equal(1, 1);
        foreach (var points in new[] { live, copy.GetZonedPoints() })
        {
            points.Select(p => p.Timestamp.Offset).Should().Equal(Offset.FromHours(-10), Offset.FromHours(14));
            points.Select(p => p.Timestamp.LocalDateTime).Should().Equal(
                new LocalDateTime(2011, 12, 29, 23, 0), new LocalDateTime(2011, 12, 31, 0, 0));
        }
    }

    [Fact]
    public void SubMinuteOffsetsOnlyPreventNativeLocalProjection()
    {
        var zone = DateTimeZone.ForOffset(Offset.FromSeconds(871));
        var start = _epoch - Duration.FromSeconds(871);
        var source = NodaTimeSeries<int>.Create(Granularity.Day, timeZone: zone);
        source.SetSegment(start, start + Duration.FromDays(2), 2);
        IReadOnlyNodaTimeSeries<int> readOnly = source;
        var native = readOnly.AsDateTimeOffsetSeries();
        var copy = native.ToNodaTimeSeries();
        var points = native.GetZonedPoints();
        native.TimeZone.Should().BeNull();
        native.CalendarId.Should().Be(zone.Id);
        source.IsContiguous.Should().BeTrue();
        native.GetUtcPoints().First().Timestamp.EqualsExact(start.ToDateTimeOffset()).Should().BeTrue();
        native.GetValues().Should().Equal(2, 2);
        FluentActions.Invoking(() => points.First()).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => native.MinDate).Should().Throw<ArgumentException>();
        source[start] = 4;
        native.GetValues().Should().Equal(4, 2);
        copy.GetValues().Should().Equal(2, 2);
        copy.TimeZone.Should().BeSameAs(zone);
        copy.GetRuns().Single().StartInclusive.Should().Be(start);
        source.GetChangePoints().First().Timestamp.Should().Be(start);
        readOnly.GetZonedPoints().First().Timestamp.Offset.Seconds.Should().Be(871);
        var month = source.CreateAggregationPlan(Granularity.Month);
        source.Sum(month).GetValues().Single().Should().Be(6);
    }

    [Fact]
    public void LabeledViewsRoundTripAndCopyNativeRulesEvenWithATzdbName()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("Europe/Berlin", TimeSpan.FromMinutes(345), "Test", "Test");
        var source = TimeSeries<int>.CreateIrregular(timeZone: zone);
        var instant = _nativeEpoch.AddTicks(-1);
        source[instant] = 2;
        IReadOnlyTimeSeries<int> native = source.WithMetadata("test");
        var view = native.AsNodaTimeSeries().WithMetadata("Noda").WithMetadata(1);
        var live = view.AsDateTimeOffsetSeries();
        var roundTrip = live.AsNodaTimeSeries();
        var copy = view.ToDateTimeOffsetSeries();
        var zoned = view.GetZonedPoints();
        var sum = view + view;
        source[instant] = 5;
        live.Should().NotBeAssignableTo<TimeSeries<int>>();
        roundTrip.Should().NotBeAssignableTo<NodaTimeSeries<int>>();
        view.TimeZone.Should().BeNull();
        view.CalendarId.Should().Be(zone.Id);
        view.CalendarVersion.Should().BeNull();
        zoned.Single().Timestamp.Offset.Should().Be(Offset.FromHoursAndMinutes(5, 45));
        zoned.Single().Timestamp.ToInstant().Should().Be(_epoch.PlusTicks(-1));
        view.GetValues().Should().Equal(5);
        live.GetValues().Should().Equal(5);
        roundTrip.GetValues().Should().Equal(5);
        copy.TimeZone.Should().BeSameAs(zone);
        copy.GetValues().Should().Equal(2);
        copy.GetZonedPoints().Single().Timestamp.Offset.Should().Be(zone.BaseUtcOffset);
        live.GetUtcPoints().Single().Timestamp.Offset.Should().Be(TimeSpan.Zero);
        sum.CalendarId.Should().Be(zone.Id);
        sum.GetZonedPoints().Single().Timestamp.Offset.Should().Be(Offset.FromHoursAndMinutes(5, 45));
        sum.GetValues().Should().Equal(4);
    }

    [Fact]
    public void RepeatedAndSkippedHoursUseTheRetainedTzdbZone()
    {
        var berlin = DateTimeZoneProviders.Tzdb["Europe/Berlin"];
        var source = NodaTimeSeries<int>.Create(Granularity.Hour, timeZone: berlin);
        var spring = Instant.FromUtc(2026, 3, 29, 0, 0);
        var autumn = Instant.FromUtc(2026, 10, 25, 0, 0);
        var next = autumn + Duration.FromHours(1);
        source.SetSegment(spring, spring + Duration.FromHours(2), 1);
        source[autumn] = 2;
        source[next] = 3;
        var local = source.GetZonedPoints().ToArray();
        local.Select(p => p.Timestamp.Hour).Should().Equal(1, 3, 2, 2);
        local.Select(p => p.Timestamp.Offset.Seconds).Should().Equal(3600, 7200, 7200, 3600);
        var native = source.AsDateTimeOffsetSeries();
        var snapshot = source.ToDateTimeOffsetSeries();
        foreach (var converted in new[] { native, snapshot })
        {
            converted.TimeZone.Should().BeNull();
            converted.CalendarId.Should().Be(berlin.Id);
            converted.CalendarVersion.Should().Be(DateTimeZoneProviders.Tzdb.VersionId);
            converted.GetZonedPoints().Select(p => (p.Timestamp.Ticks, p.Timestamp.Offset, p.Value))
                .Should().Equal(local.Select(p =>
                {
                    var timestamp = p.Timestamp.ToDateTimeOffset();
                    return (timestamp.Ticks, timestamp.Offset, p.Value);
                }));
            converted.GetUtcPoints().Select(p => (Instant.FromDateTimeOffset(p.Timestamp), p.Value))
                .Should().Equal(source.GetUtcPoints().Select(p => (p.Timestamp, p.Value)));
            converted.Sum(Granularity.Day).AsNodaTimeSeries().GetUtcPoints()
                .Should().Equal(source.Sum(Granularity.Day).GetUtcPoints());
        }
        native[local[2].Timestamp.ToDateTimeOffset()] = 9;
        source[autumn].Should().Be(9);
        source[next].Should().Be(3);
        snapshot.GetValues().Should().Equal(1, 1, 2, 3);
        native.ToNodaTimeSeries().TimeZone.Should().BeSameAs(berlin);
        snapshot.AsNodaTimeSeries().TimeZone.Should().BeSameAs(berlin);
    }

    [Fact]
    public void NativeBerlinReadersAndDailyRollupsKeepTheRetainedRulesAfterConversion()
    {
        var berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
        var source = TimeSeries<int>.Create(Granularity.Hour, timeZone: berlin);
        var repeated = new DateTimeOffset(2026, 10, 25, 0, 0, 0, TimeSpan.Zero);
        source[repeated] = 3;
        source[repeated.AddHours(1)] = 4;
        source[repeated.AddHours(23)] = 8;

        var view = source.AsNodaTimeSeries();
        var copy = source.ToNodaTimeSeries();
        var expected = source.GetZonedPoints().Select(p => (p.Timestamp.Ticks, p.Timestamp.Offset, p.Value));
        foreach (var converted in new[] { view, copy })
        {
            converted.TimeZone.Should().BeNull();
            converted.CalendarId.Should().Be(berlin.Id);
            converted.CalendarVersion.Should().Be(source.CalendarVersion);
            converted.GetZonedPoints().Select(p =>
            {
                var timestamp = p.Timestamp.ToDateTimeOffset();
                return (timestamp.Ticks, timestamp.Offset, p.Value);
            }).Should().Equal(expected);
            converted.GetUtcPoints().Should().Equal(
                new NodaTimeSeriesPoint<int>(Instant.FromUtc(2026, 10, 25, 0, 0), 3),
                new NodaTimeSeriesPoint<int>(Instant.FromUtc(2026, 10, 25, 1, 0), 4),
                new NodaTimeSeriesPoint<int>(Instant.FromUtc(2026, 10, 25, 23, 0), 8));
            converted.Sum(Granularity.Day).AsDateTimeOffsetSeries().GetUtcPoints()
                .Should().Equal(source.Sum(Granularity.Day).GetUtcPoints());
        }
        view.AsDateTimeOffsetSeries().TimeZone.Should().BeSameAs(berlin);
        copy.ToDateTimeOffsetSeries().TimeZone.Should().BeSameAs(berlin);
    }

    [Fact]
    public void OverflowDoesNotClampOrBlockAbsoluteReads()
    {
        var zone = DateTimeZone.ForOffset(Offset.FromHours(1));
        var source = NodaTimeSeries<int>.CreateIrregular(timeZone: zone);
        var last = Instant.MaxValue.PlusNanoseconds(-99);
        source[last] = 7;
        var native = source.AsDateTimeOffsetSeries();
        FluentActions.Invoking(() => native.MaxDate).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => native.GetZonedPoints().Single()).Should().Throw<ArgumentException>();
        native.WithMetadata("end").GetUtcPoints().Single().Timestamp.Should().Be(DateTimeOffset.MaxValue);
        native.GetValues().Single().Should().Be(7);
        source.GetUtcPoints().Single().Timestamp.Should().Be(last);
        source.Sum(source.CreateAggregationPlan(Granularity.Hour)).GetValues().Single().Should().Be(7);
        var week = source.Sum(source.CreateAggregationPlan(Granularity.Week));
        week.GetUtcPoints().Single().Timestamp.Should().Be(Instant.FromUtc(9999, 12, 26, 23, 0));
        week.GetRuns().Single().EndExclusive.Should().BeNull();
    }

    [Fact]
    public void NativeViewsAndCopiesFollowTheOriginalCairoTransitionRules()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");
        var at = new DateTimeOffset(2037, 10, 28, 22, 0, 0, TimeSpan.Zero);
        var source = TimeSeries<int>.Create(Granularity.Hour, timeZone: zone);
        source[at] = 2;
        foreach (var series in new[] { source.AsNodaTimeSeries(), source.ToNodaTimeSeries() })
        {
            series.CalendarId.Should().Be(zone.Id);
            var point = series.GetZonedPoints().Single();
            point.Timestamp.Offset.ToTimeSpan().Should().Be(zone.GetUtcOffset(at));
            point.Timestamp.ToInstant().Should().Be(Instant.FromDateTimeOffset(at));
        }
    }

    [Fact]
    public void ThirdPartySnapshotsRetainSuppliedNonUtcRules()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
        var native = new ExternalNative(_nativeEpoch, zone.Id) { TimeZone = zone };
        native.ToNodaTimeSeries().AsDateTimeOffsetSeries().TimeZone.Should().BeSameAs(zone);
        var tzdb = DateTimeZoneProviders.Tzdb[zone.Id];
        var noda = new ExternalNoda(_epoch) { TimeZone = tzdb, CalendarId = tzdb.Id };
        var snapshot = noda.ToDateTimeOffsetSeries();
        snapshot.CalendarId.Should().Be(tzdb.Id);
        snapshot.CalendarVersion.Should().Be(DateTimeZoneProviders.Tzdb.VersionId);
        snapshot.AsNodaTimeSeries().TimeZone.Should().BeSameAs(tzdb);
    }

    [Fact]
    public void ExternalUtcAliasesCopyAsCanonicalUtcInBothApis()
    {
        var nativeZone = TimeZoneInfo.FindSystemTimeZoneById("Etc/UTC");
        var nodaZone = DateTimeZoneProviders.Tzdb["Etc/UTC"];
        var native = new ExternalNative(_nativeEpoch, nativeZone.Id) { TimeZone = nativeZone };
        var noda = new ExternalNoda(_epoch) { TimeZone = nodaZone, CalendarId = nodaZone.Id };

        var nodaCopy = native.ToNodaTimeSeries();
        nodaCopy.CalendarId.Should().Be("UTC");
        nodaCopy.CalendarVersion.Should().BeNull();
        nodaCopy.TimeZone.Should().BeSameAs(DateTimeZone.Utc);
        nodaCopy.AsDateTimeOffsetSeries().TimeZone.Should().BeSameAs(TimeZoneInfo.Utc);

        var nativeCopy = noda.ToDateTimeOffsetSeries();
        nativeCopy.CalendarId.Should().Be("UTC");
        nativeCopy.CalendarVersion.Should().BeNull();
        nativeCopy.TimeZone.Should().BeSameAs(TimeZoneInfo.Utc);
        nativeCopy.AsNodaTimeSeries().TimeZone.Should().BeSameAs(DateTimeZone.Utc);
    }

    [Fact]
    public void CanonicalUtcExposesTheTypedZoneInBothLiveAndCopiedViews()
    {
        IReadOnlyTimeSeries<int> native = TimeSeries<int>.Create(Granularity.Day);
        IReadOnlyNodaTimeSeries<int> noda =
            NodaTimeSeries<int>.Create(Granularity.Day, timeZone: DateTimeZoneProviders.Tzdb["Etc/UTC"]);

        foreach (var target in new[] { native.AsNodaTimeSeries(), native.ToNodaTimeSeries() })
        {
            target.CalendarId.Should().Be("UTC");
            target.TimeZone.Should().BeSameAs(DateTimeZone.Utc);
        }

        foreach (var target in new[] { noda.AsDateTimeOffsetSeries(), noda.ToDateTimeOffsetSeries() })
        {
            target.CalendarId.Should().Be("UTC");
            target.TimeZone.Should().BeSameAs(TimeZoneInfo.Utc);
        }
    }

    [Fact]
    public void DefaultArgumentsStillSelectTheOriginalFactories()
    {
        TimeSeries<int>.Create(Granularity.Hour, default, default).TimeZone.Should().BeSameAs(TimeZoneInfo.Utc);
        NodaTimeSeries<int>.Create(Granularity.Hour, default, default).TimeZone.Should().BeSameAs(DateTimeZone.Utc);
    }

    [Theory]
    [InlineData("Europe/Berlin")]
    [InlineData("Europe/London")]
    [InlineData("America/New_York")]
    [InlineData("America/Los_Angeles")]
    [InlineData("Australia/Lord_Howe")]
    [InlineData("Pacific/Chatham")]
    [InlineData("Asia/Kathmandu")]
    public void IndependentProvidersAgreeOnBucketStartsAndValuesAcrossLeapYears(string id)
    {
        var nativeZone = TimeZoneInfo.FindSystemTimeZoneById(id);
        var nodaZone = DateTimeZoneProviders.Tzdb[id];
        var start = new DateTimeOffset(2016, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var input = TimeSeries<int>.Create(Granularity.Hour);
        int hours = (int)(start.AddYears(5) - start).TotalHours;
        for (int hour = 0; hour < hours; hour++)
            if (hour % 19 != 0)
                input[start.AddHours(hour)] = hour % 101;

        var noda = input.AsNodaTimeSeries();
        foreach (var target in new[] { Granularity.HalfDay, Granularity.Day, Granularity.Week,
                     Granularity.Month, Granularity.QuaterYear, Granularity.HalfYear, Granularity.Year })
        {
            var nativeResult = input.Sum(target, nativeZone);
            var nodaResult = noda.Sum(target, nodaZone).AsDateTimeOffsetSeries();
            nodaResult.GetUtcPoints().Should().Equal(nativeResult.GetUtcPoints(), "both providers agree for {0} in {1}", target, id);
        }
    }

    [Theory]
    [InlineData(Granularity.Hour, TimeSeriesProfile.Performance)]
    [InlineData(Granularity.Hour, TimeSeriesProfile.Balanced)]
    [InlineData(Granularity.Hour, TimeSeriesProfile.MemoryEfficient)]
    [InlineData(Granularity.NonStandard, TimeSeriesProfile.Performance)]
    public void LiveViews_ObserveGrowthInBothDirectionsAndSnapshotsStayIndependent(
        Granularity granularity, TimeSeriesProfile profile)
    {
        var native = TimeSeries<int>.Create(granularity, profile, capacity: 1);
        var noda = native.AsNodaTimeSeries();
        var reverse = noda.AsDateTimeOffsetSeries();
        native[_nativeEpoch] = 0;
        for (int i = 1; i <= 1024; i++)
        {
            noda[_epoch - Duration.FromHours(i)] = -i;
            reverse[_nativeEpoch.AddHours(i)] = i;
        }
        noda.Optimize();
        native.Count.Should().Be(2049);
        native.MinDate.Should().Be(_nativeEpoch.AddHours(-1024));
        noda.MaxDate.Should().Be(_epoch + Duration.FromHours(1024));
        native[_nativeEpoch.AddHours(-1024)].Should().Be(-1024);
        noda[_epoch + Duration.FromHours(1024)].Should().Be(1024);

        noda.Remove(_epoch).Should().BeTrue();
        native.TryGetValue(_nativeEpoch, out _).Should().BeFalse();
        native.RemoveSegment(_nativeEpoch.AddHours(-1024), _nativeEpoch.AddHours(-3));
        noda.MinDate.Should().Be(_epoch - Duration.FromHours(3));

        var nativeCopy = noda.ToDateTimeOffsetSeries();
        var nodaCopy = native.ToNodaTimeSeries();
        nativeCopy.Granularity.Should().Be(granularity);
        nodaCopy.Profile.Should().Be(profile);
        nodaCopy.GetUtcPoints().Should().Equal(noda.GetUtcPoints());
        nativeCopy.GetUtcPoints().Should().Equal(native.GetUtcPoints());
        nodaCopy[_epoch] = 42;
        nativeCopy.TryGetValue(_nativeEpoch, out _).Should().BeFalse();
        nativeCopy.Clear();
        native.Count.Should().Be(1027);
        noda.Clear();
        native.Count.Should().Be(0);
        reverse[_nativeEpoch] = 19;
        noda[_epoch].Should().Be(19);
        nodaCopy[_epoch].Should().Be(42);
    }

    [Fact]
    public void ReadOnlyViews_CannotRecoverMutableOwnerEvenAfterRoundTrip()
    {
        var source = NodaTimeSeries<int>.Create(Granularity.Hour,
            new TimeSeriesOptions { Profile = TimeSeriesProfile.Balanced });
        IReadOnlyNodaTimeSeries<int> readOnly = source;
        var native = readOnly.AsDateTimeOffsetSeries();
        var noda = native.AsNodaTimeSeries();
        var again = noda.AsDateTimeOffsetSeries();
        native.Should().NotBeAssignableTo<TimeSeries<int>>();
        noda.Should().NotBeAssignableTo<NodaTimeSeries<int>>();
        again.Should().NotBeAssignableTo<TimeSeries<int>>();
        source[_epoch.PlusTicks(-1).FloorTo(Granularity.Hour)] = 17;
        again[_nativeEpoch.AddTicks(-1).FloorTo(Granularity.Hour)].Should().Be(17);
        noda.MinDate.Should().Be(_epoch - Duration.FromHours(1));
        native.Profile.Should().Be(TimeSeriesProfile.Balanced);
        var copy = native.ToNodaTimeSeries();
        copy[_epoch.PlusTicks(-1).FloorTo(Granularity.Hour)] = -9;
        copy.Count.Should().Be(1);
        copy.MinDate.Should().Be(_epoch - Duration.FromHours(1));
        source[_epoch.PlusTicks(-1).FloorTo(Granularity.Hour)].Should().Be(17);
        var nativeCopy = noda.ToDateTimeOffsetSeries();
        source.Clear();
        again.Count.Should().Be(0);
        nativeCopy[_nativeEpoch.AddTicks(-1).FloorTo(Granularity.Hour)].Should().Be(17);
    }

    [Fact]
    public void NativeReadOnlyReference_RestrictsAccessAndStillReflectsGrowth()
    {
        var source = TimeSeries<int>.CreateIrregular();
        IReadOnlyTimeSeries<int> readOnly = source;
        var view = readOnly.AsNodaTimeSeries();
        view.Should().NotBeAssignableTo<NodaTimeSeries<int>>();
        source[_nativeEpoch.ToOffset(TimeSpan.FromHours(-7))] = 7;
        view.GetUtcPoints().Should().Equal(new NodaTimeSeriesPoint<int>(_epoch, 7));
        source[_nativeEpoch.AddTicks(1)] = 9;
        view.TryGetValue(_epoch.PlusTicks(1), out var value).Should().BeTrue();
        value.Should().Be(9);
        view.AsDateTimeOffsetSeries().Should().NotBeAssignableTo<TimeSeries<int>>();
    }

    [Fact]
    public void NodaCalendar_SurvivesNativeRollupAndPlanExecutionWithoutRebucketing()
    {
        var berlin = DateTimeZoneProviders.Tzdb["Europe/Berlin"];
        var hourly = NodaTimeSeries<int>.Create(Granularity.Hour);
        var start = Instant.FromUtc(2026, 2, 28, 23, 0);
        var end = Instant.FromUtc(2026, 3, 31, 22, 0);
        hourly.SetSegment(start, end, 1);
        var plan = hourly.CreateAggregationPlan(Granularity.Day, berlin);
        var daily = hourly.AsDateTimeOffsetSeries().Sum(plan);
        daily.Count.Should().Be(31);
        daily.CalendarVersion.Should().Be(DateTimeZoneProviders.Tzdb.VersionId);
        daily.MinDate.Should().Be(start.ToDateTimeOffset());
        daily.MaxDate.Should().Be(Instant.FromUtc(2026, 3, 30, 22, 0).ToDateTimeOffset());
        foreach (var copy in new[] { daily.AsNodaTimeSeries(), daily.ToNodaTimeSeries() })
        {
            copy.CalendarId.Should().Be(berlin.Id);
            copy.CalendarVersion.Should().Be(DateTimeZoneProviders.Tzdb.VersionId);
            copy.TimeZone.Should().BeSameAs(berlin);
            copy.Sum(Granularity.Month).GetUtcPoints().Should().Equal(new NodaTimeSeriesPoint<int>(start, 743));
            var roundTrip = copy.ToDateTimeOffsetSeries();
            roundTrip.TimeZone.Should().BeNull();
            roundTrip.GetUtcPoints().Should().Equal(daily.GetUtcPoints());
            roundTrip.Sum(Granularity.Month)[start.ToDateTimeOffset()].Should().Be(743);
            roundTrip[_nativeEpoch.AddHours(-1)] = 0;
            daily.Count.Should().Be(31);
        }
    }

    [Fact]
    public void NativeCalendar_SurvivesNodaRollupAndPlanExecution()
    {
        var berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
        var hourly = TimeSeries<int>.Create(Granularity.Hour);
        var start = new DateTimeOffset(2026, 9, 30, 22, 0, 0, TimeSpan.Zero);
        hourly.SetSegment(start, start.AddHours(745), 1);
        var plan = hourly.CreateAggregationPlan(Granularity.Day, berlin);
        var daily = hourly.ToNodaTimeSeries().Sum(plan);
        daily.CalendarId.Should().Be(berlin.Id);
        daily.CalendarVersion.Should().BeNull();
        daily.TimeZone.Should().BeNull();
        daily.Count.Should().Be(31);
        daily[Instant.FromUtc(2026, 10, 24, 22, 0)].Should().Be(25);
        var nativeCopy = daily.ToDateTimeOffsetSeries();
        nativeCopy.TimeZone.Should().BeSameAs(berlin);
        var monthly = daily.Sum(Granularity.Month);
        monthly.GetUtcPoints().Should().Equal(new NodaTimeSeriesPoint<int>(Instant.FromDateTimeOffset(start), 745));
        daily.Clear();
        nativeCopy.AsNodaTimeSeries().Sum(Granularity.Month).GetUtcPoints().Should().Equal(monthly.GetUtcPoints());
    }

    [Fact]
    public void ExternalContracts_AllowSnapshotsButRejectLiveViewsAndUnsupportedPrecision()
    {
        var externalNative = new ExternalNative(_nativeEpoch.AddTicks(-1));
        var externalNoda = new ExternalNoda(_epoch.PlusTicks(-1));
        externalNative.ToNodaTimeSeries().GetUtcPoints().Should().Equal(externalNoda.GetUtcPoints());
        externalNoda.ToDateTimeOffsetSeries().GetUtcPoints().Should().Equal(externalNative.GetUtcPoints());
        FluentActions.Invoking(() => externalNative.AsNodaTimeSeries()).Should().Throw<NotSupportedException>();
        FluentActions.Invoking(() => externalNoda.AsDateTimeOffsetSeries()).Should().Throw<NotSupportedException>();
        FluentActions.Invoking(() => new ExternalNoda(_epoch.PlusNanoseconds(-1)).ToDateTimeOffsetSeries())
            .Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => new ExternalNative(_nativeEpoch, "Europe/Berlin").ToNodaTimeSeries())
            .Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void LabeledExternalNodaSourceCanBeCopiedButNotShared()
    {
        var labeled = new ExternalNoda(_epoch.PlusTicks(-1)).WithMetadata("external");
        labeled.ToDateTimeOffsetSeries().GetUtcPoints().Should().Equal(
            new TimeSeriesPoint<int>(_nativeEpoch.AddTicks(-1), 0));
        FluentActions.Invoking(() => labeled.AsDateTimeOffsetSeries()).Should().Throw<NotSupportedException>()
            .WithMessage("*Use ToDateTimeOffsetSeries to copy*");

        FluentActions.Invoking(() => new ExternalNoda(_epoch.PlusNanoseconds(-1)).WithMetadata(1).ToDateTimeOffsetSeries())
            .Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => new ExternalNoda(Instant.MinValue).WithMetadata(1).ToDateTimeOffsetSeries())
            .Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void MetadataViews_RetainCalendarAndReadOnlyAccess()
    {
        var input = NodaTimeSeries<int>.CreateIrregular();
        input[_epoch] = 4;
        var days = input.Sum(Granularity.Day, DateTimeZoneProviders.Tzdb["Europe/Berlin"]);
        IReadOnlyNodaTimeSeries<int> readOnly = days;
        var tagged = readOnly.AsDateTimeOffsetSeries().WithMetadata("meter");
        var view = tagged.AsNodaTimeSeries();
        var snapshot = tagged.ToNodaTimeSeries();
        var nodaTagged = readOnly.WithMetadata("meter");
        var nativeView = nodaTagged.AsDateTimeOffsetSeries();
        var nativeSnapshot = nodaTagged.ToDateTimeOffsetSeries();
        view.Should().NotBeAssignableTo<NodaTimeSeries<int>>();
        nativeView.Should().NotBeAssignableTo<TimeSeries<int>>();
        view.CalendarVersion.Should().Be(days.CalendarVersion);
        nativeView.CalendarVersion.Should().Be(days.CalendarVersion);
        (tagged + tagged).Sum(Granularity.Month).GetValues().Single().Should().Be(8);
        days.Clear();
        view.Count.Should().Be(0);
        nativeView.Count.Should().Be(0);
        snapshot.Sum(Granularity.Month).GetValues().Single().Should().Be(4);
        nativeSnapshot.AsNodaTimeSeries().TimeZone.Should().BeSameAs(days.TimeZone);
        nativeSnapshot.GetValues().Should().Equal(4);
    }

    private sealed class ExternalNative(DateTimeOffset at, string? calendarId = null) : IReadOnlyTimeSeries<int>
    {
        public Granularity Granularity => Granularity.NonStandard;
        public string CalendarId => calendarId ?? "UTC";
        public TimeZoneInfo? TimeZone { get; init; } = calendarId is null ? TimeZoneInfo.Utc : null;
        public int Count => 1;
        public DateTimeOffset MinDate => at;
        public DateTimeOffset MaxDate => at;
        public int this[DateTimeOffset timestamp] => timestamp == at ? 0 : throw new KeyNotFoundException();
        public bool TryGetValue(DateTimeOffset timestamp, out int value)
        {
            value = 0;
            return timestamp == at;
        }
        public IEnumerable<TimeSeriesPoint<int>> GetUtcPoints() => [new(at.ToUniversalTime(), 0)];
    }

    private sealed class ExternalNoda(Instant at) : IReadOnlyNodaTimeSeries<int>
    {
        public Granularity Granularity => Granularity.NonStandard;
        public int Count => 1;
        public DateTimeZone TimeZone { get; init; } = DateTimeZone.Utc;
        public string CalendarId { get; init; } = "UTC";
        public Instant MinDate => at;
        public Instant MaxDate => at;
        public int this[Instant timestamp] => timestamp == at ? 0 : throw new KeyNotFoundException();
        public bool TryGetValue(Instant timestamp, out int value)
        {
            value = 0;
            return timestamp == at;
        }
        public IEnumerable<NodaTimeSeriesPoint<int>> GetUtcPoints() => [new(at, 0)];
    }
}
