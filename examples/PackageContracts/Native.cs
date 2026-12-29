using Chrono.TimeSeries;

var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
var start = new DateTimeOffset(2026, 3, 28, 23, 0, 0, TimeSpan.Zero);
var readings = TimeSeries<int>.Create(Granularity.Hour, timeZone: zone);
readings.SetSegment(start, start.AddHours(23), 1);
IReadOnlyTimeSeries<int> daily = readings.Sum(Granularity.Day);
var local = daily.GetPoints().Single();
if (daily.TimeZone != zone || local.Value != 23 ||
    !local.Timestamp.EqualsExact(start.ToOffset(TimeSpan.FromHours(1))) ||
    !daily.GetUtcPoints().Single().Timestamp.EqualsExact(start) || daily.GetValues().Single() != 23)
    throw new Exception("Unexpected native total or timestamp.");
