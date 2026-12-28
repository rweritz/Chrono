using Chrono.TimeSeries;
using Chrono.TimeSeries.NodaTime;
using NodaTime;

var start = Instant.FromUtc(1960, 1, 1, 0, 0);
var source = NodaTimeSeries<int>.Create(Granularity.Hour);
source[start] = 2;
var view = source.AsDateTimeOffsetSeries();
var copy = view.ToNodaTimeSeries();
view.Clear();
if (source.Count != 0 || copy[start] != 2 || Period.FromDays(1).Days != 1)
    throw new Exception("Invalid bridge behavior.");
