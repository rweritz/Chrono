using Aion;

var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
var start = new DateTimeOffset(2026, 3, 28, 23, 0, 0, TimeSpan.Zero);
var readings = TimeSeries<int>.Create(granularity: Granularity.Hour, timeZone: zone);
readings.SetSegment(start, start.AddHours(23), 1);
IReadOnlyTimeSeries<int> daily = readings.Sum(targetGranularity: Granularity.Day);
var local = daily.GetPoints().Single();
if (daily.Granularity != Granularity.Day || daily.TimeZone != zone || local.Value != 23 ||
    !local.Timestamp.EqualsExact(start.ToOffset(TimeSpan.FromHours(1))) ||
    !daily.GetUtcPoints().Single().Timestamp.EqualsExact(start) || daily.GetValues().Single() != 23)
    throw new Exception("Unexpected native total or timestamp.");

var catalog = new SeriesCatalog<int>();
var meter = catalog.Add("Meter / 1", "Meter", "kWh", readings);
if (meter.Granularity != Granularity.Hour || catalog.GetData(catalog.Get("Meter / 1").Id)[start] != 1)
    throw new Exception("Unexpected core catalog result.");
