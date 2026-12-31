using Aion;

var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
var start = new DateTimeOffset(2026, 3, 28, 23, 0, 0, TimeSpan.Zero);
var readings = TimeSeries<int>.Create(Granularity.Hour, timeZone: zone);
var firstReading = start.AddMinutes(37);
readings.SetSegment(firstReading.FloorTo(Granularity.Hour), firstReading.AddHours(23).FloorTo(Granularity.Hour), 1);
IReadOnlyTimeSeries<int> daily = readings.Sum(Granularity.Day);
var local = daily.GetPoints().Single();
if (daily.TimeZone != zone || local.Value != 23 ||
    !local.Timestamp.EqualsExact(start.ToOffset(TimeSpan.FromHours(1))) ||
    !daily.GetUtcPoints().Single().Timestamp.EqualsExact(start) || daily.GetValues().Single() != 23)
    throw new Exception("Unexpected native total or timestamp.");

var meter = readings.WithMetadata(new { DeviceId = "Meter / 1", Unit = "kWh" });
var byDevice = new Dictionary<string, IReadOnlyTimeSeries<int>>
{
    [meter.Metadata.DeviceId] = meter
};
readings[start] = 2;
if (meter.Period != Granularity.Hour || byDevice["Meter / 1"][start] != 2)
    throw new Exception("Unexpected live metadata result.");
