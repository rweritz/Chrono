using Aion;
using Aion.NodaTime;
using NodaTime;

var zone = DateTimeZoneProviders.Tzdb["Europe/Berlin"];
var date = new LocalDate(2026, 10, 25);
var start = zone.AtStartOfDay(date).ToInstant();
var end = zone.AtStartOfDay(date + Period.FromDays(1)).ToInstant();
var readings = NodaTimeSeries<decimal>.Create(granularity: Granularity.Hour, timeZone: zone);
readings.SetSegment(start, end, 1m);
if (readings[start.PlusTicks(1).FloorTo(granularity: Granularity.Hour)] != 1m)
    throw new Exception("Unexpected hourly reading.");
var plan = readings.CreateAggregationPlan(targetGranularity: Granularity.Day);
if (!readings.IsContiguous || !readings.HasCompleteCoverage(start, end) ||
    readings.GetGaps().Any() || readings.GetChangePoints().Single().Timestamp != start)
    throw new Exception("Unexpected hourly coverage.");
var totals = readings.Sum(plan);
var point = totals.GetZonedPoints().Single();
if (plan.SourceGranularity != readings.Granularity || plan.TargetGranularity != Granularity.Day ||
    totals.Granularity != plan.TargetGranularity || point.Timestamp.Date != date || point.Timestamp.Offset != Offset.FromHours(2) ||
    point.Timestamp.ToInstant() != start || totals.GetValues().Single() != 25 ||
    totals[start] != 25 || readings.Count(plan)[start] != 25 ||
    totals.Sum(Granularity.Month).GetUtcPoints().Single().Value != 25)
    throw new Exception("Unexpected NodaTime total.");

var labeled = readings.WithMetadata(new { DeviceId = "Plant A/42", Unit = "kW" });
readings[start] = 2m;
if (labeled[start] != 2m || labeled.Metadata.Unit != "kW")
    throw new Exception("Expected the labeled view to keep its unit and read the updated observation.");
