using Aion;
using Aion.NodaTime.Generation;
using NodaTime;

var zone = DateTimeZoneProviders.Tzdb["Europe/Berlin"];
var series = NodaTimeSeriesGenerator.Constant(Granularity.Hour, 0)
    .WithTimeZone(zone).DuringLocalDay(new LocalDate(2026, 10, 25)).Build();
if (!ReferenceEquals(series.TimeZone, zone) || series.Count != 25 || series.MaxDate != Instant.FromUtc(2026, 10, 25, 22, 0))
    throw new InvalidOperationException("Expected 25 observations in the retained Berlin calendar.");
