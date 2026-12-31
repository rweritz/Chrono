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

var catalog = new SeriesCatalog<int>();
var meter = catalog.Add("Meter / 1", "Meter", "kWh", readings);
if (meter.Granularity != Granularity.Hour || catalog.GetData(catalog.Get("Meter / 1").Id)[start] != 1)
    throw new Exception("Unexpected core catalog result.");
