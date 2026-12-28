using Chrono.TimeSeries;
using Chrono.TimeSeries.NodaTime;
using NodaTime;

var zone = DateTimeZoneProviders.Tzdb["Europe/Berlin"];
var date = new LocalDate(2026, 10, 25);
var start = zone.AtStartOfDay(date).ToInstant();
var end = zone.AtStartOfDay(date + Period.FromDays(1)).ToInstant();
var readings = NodaTimeSeries<decimal>.Create(Granularity.Hour);
readings.SetSegment(start, end, 1m);
var plan = readings.CreateAggregationPlan(Granularity.Day, zone);
var totals = readings.Sum(plan);
if (totals[start] != 25 || readings.Count(plan)[start] != 25 ||
    totals.Sum(Granularity.Month).Single().Value != 25)
    throw new Exception("Unexpected NodaTime total.");
