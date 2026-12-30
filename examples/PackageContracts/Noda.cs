using Aion;
using Aion.NodaTime;
using NodaTime;

var zone = DateTimeZoneProviders.Tzdb["Europe/Berlin"];
var date = new LocalDate(2026, 10, 25);
var start = zone.AtStartOfDay(date).ToInstant();
var end = zone.AtStartOfDay(date + Period.FromDays(1)).ToInstant();
var readings = NodaTimeSeries<decimal>.Create(Granularity.Hour, timeZone: zone);
readings.SetSegment(start, end, 1m);
if (readings[start.PlusTicks(1).FloorTo(Granularity.Hour)] != 1m)
    throw new Exception("Unexpected hourly reading.");
var plan = readings.CreateAggregationPlan(Granularity.Day);
var totals = readings.Sum(plan);
var point = totals.GetZonedPoints().Single();
if (point.Timestamp.Date != date || point.Timestamp.Offset != Offset.FromHours(2) ||
    point.Timestamp.ToInstant() != start || totals.GetValues().Single() != 25 ||
    totals[start] != 25 || readings.Count(plan)[start] != 25 ||
    totals.Sum(Granularity.Month).Single().Value != 25)
    throw new Exception("Unexpected NodaTime total.");
