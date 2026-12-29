using Chrono.TimeSeries;
using Chrono.TimeSeries.NodaTime;
using NodaTime;

var start = Instant.FromUtc(1960, 1, 1, 0, 0);
var zone = DateTimeZoneProviders.Tzdb["Europe/Berlin"];
var source = NodaTimeSeries<int>.Create(Granularity.Hour, timeZone: zone);
source[start] = 2;
var view = source.AsDateTimeOffsetSeries();
var copy = view.ToNodaTimeSeries();
if (view.CalendarId != zone.Id || view.MinDate.Offset != TimeSpan.FromHours(1) ||
    view.GetUtcPoints().Single().Timestamp.Offset != TimeSpan.Zero || copy.TimeZone != zone)
    throw new Exception("Lost calendar rules.");
view.Clear();
if (source.Count != 0 || copy[start] != 2 || Period.FromDays(1).Days != 1)
    throw new Exception("Invalid bridge behavior.");
