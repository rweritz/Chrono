using Chrono;

var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
var start = new DateTimeOffset(2026, 3, 28, 23, 0, 0, TimeSpan.Zero);
var readings = TimeSeries<int>.Create(Granularity.Hour);
readings.SetSegment(start, start.AddHours(23), 1);
if (readings.Sum(Granularity.Day, zone)[start] != 23)
    throw new Exception("Unexpected native total.");

var catalog = new SeriesCatalog<int>();
var meter = catalog.Add("Meter / 1", "Meter", "kWh", readings);
if (meter.Granularity != Granularity.Hour || catalog.GetData(catalog.Get("Meter / 1").Id)[start] != 1)
    throw new Exception("Unexpected core catalog result.");
