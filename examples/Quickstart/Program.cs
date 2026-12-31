using Aion;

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
var daily = net.Sum(Granularity.Day).GetUtcPoints().Single();
Console.WriteLine($"{daily.Timestamp:yyyy-MM-dd}  {daily.Value} kWh from the two hours with both readings.");

Console.WriteLine("4. Find a live series by device ID.");
var meter = net.WithMetadata(new { DeviceId = "Home / Net", DisplayName = "Net electricity use", Unit = "kWh" });
var byDevice = new Dictionary<string, IReadOnlyTimeSeries<int>>
{
    [meter.Metadata.DeviceId] = meter
};
var data = byDevice["Home / Net"];
Console.WriteLine($"{meter.Metadata.DisplayName} at {start:HH:mm} UTC = {data[start]} {meter.Metadata.Unit}");

static string Reading(IReadOnlyTimeSeries<int> series, DateTimeOffset time) =>
    series.TryGetValue(time, out var value) ? value.ToString() : "missing";
