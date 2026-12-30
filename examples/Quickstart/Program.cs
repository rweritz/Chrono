using Chrono;

Console.WriteLine("1. Record electricity use and solar production in hourly UTC slots.");
var day = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);
var start = day.AddHours(9);
var usage = TimeSeries<int>.Create(Granularity.Hour);
var solar = TimeSeries<int>.Create(Granularity.Hour);

usage[start] = 5;
usage[start.AddHours(1)] = 6;
usage[start.AddHours(2)] = 4;
solar[start] = 2;
// The solar meter missed 10:00. An absent reading is different from a measured zero.
solar[start.AddHours(2)] = 0;

Console.WriteLine("2. Subtract solar from usage. Only matching timestamps produce a result.");
var net = usage - solar;
Console.WriteLine("UTC    Usage    Solar    Net (kWh)");
for (var hour = 0; hour < 3; hour++)
{
    var time = start.AddHours(hour);
    Console.WriteLine($"{time:HH:mm}  {usage[time],5}  {Reading(solar, time),7}  {Reading(net, time),7}");
}

Console.WriteLine("3. Add the available net readings into a daily bucket.");
var daily = net.Sum(Granularity.Day);
Console.WriteLine($"{day:yyyy-MM-dd}  {daily[day]} kWh from the two hours with both readings.");

Console.WriteLine("4. Find the original series by name, then read its data by ID.");
var catalog = new SeriesCatalog<int>();
catalog.Add("Home / Net", "Net electricity use", "kWh", net);
var meter = catalog.Get("Home / Net");
var data = catalog.GetData(meter.Id);
Console.WriteLine($"{meter.DisplayName} at {start:HH:mm} UTC = {data[start]} {meter.Unit}");

static string Reading(IReadOnlyTimeSeries<int> series, DateTimeOffset time) =>
    series.TryGetValue(time, out var value) ? value.ToString() : "missing";
