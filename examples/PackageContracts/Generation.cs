using Aion;

var start = DateTimeOffset.UnixEpoch;
var builder = TimeSeriesGenerator.LinearTrend(Granularity.Hour, 10m, 0.5m)
    .WithStart(start).WithCount(4);
var series = TimeSeriesGenerator.Sparse(builder).WithGap(start.AddHours(1), start.AddHours(2)).Build();
if (series.Count != 3 || series.TryGetValue(start.AddHours(1), out _) || series[start.AddHours(2)] != 11m)
    throw new InvalidOperationException("Expected an explicit gap without shifting the trend.");
