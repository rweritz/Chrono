using Aion;
using Aion.NodaTime.Generation;
using Aion.NodaTime.Testing;
using NodaTime;

var zone = DateTimeZoneProviders.Tzdb["Europe/Berlin"];
var series = NodaTimeSeriesGenerator.Constant(Granularity.Hour, 0)
    .WithTimeZone(zone).DuringLocalDay(new LocalDate(2026, 10, 25)).Build();
var first = Instant.FromUtc(2026, 10, 24, 22, 0);
var last = Instant.FromUtc(2026, 10, 25, 22, 0);
NodaTimeSeriesAssert.HasCount(series, 25);
NodaTimeSeriesAssert.HasChangePointCount(series, first, last, expectedCount: 1);
series.Should().HaveGranularity(Granularity.Hour).And.HaveDateRange(first, last).And.HaveNoGaps();
