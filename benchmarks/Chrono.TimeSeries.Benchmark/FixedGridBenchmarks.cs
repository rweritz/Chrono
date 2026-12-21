using BenchmarkDotNet.Attributes;
using Chrono.TimeSeries.Prototypes;

namespace Chrono.TimeSeries.Benchmark;

[MemoryDiagnoser]
public class FixedGridBenchmarks
{
    private readonly FixedGrid _hour = new(TimeSpan.FromMinutes(60));
    private readonly FixedGrid _day = new(TimeSpan.FromDays(1));
    private readonly DateTimeOffset[] _times = Enumerable.Range(-4096, 8192)
        .Select(i => DateTimeOffset.UnixEpoch.AddHours(i)).ToArray();
    private DateTimeOffset[] _queries = null!;
    private SlotTimeSeries<double> _standard = null!;
    private FixedSlots _custom = null!;

    [GlobalSetup]
    public void Setup()
    {
        _standard = InsertStandard();
        _custom = (FixedSlots)InsertCustom();
        _queries = new Random(108).GetItems(_times, 4096);
    }

    [Benchmark]
    public SlotTimeSeries<double> InsertStandard()
    {
        var series = new SlotTimeSeries<double>(Period.Hour, _times.Length);
        foreach (var time in _times)
            series.Set(time, 1);
        return series;
    }

    [Benchmark]
    public object InsertCustom()
    {
        var series = new FixedSlots(_hour, _times.Length);
        foreach (var time in _times)
            series.Set(time, 1);
        return series;
    }

    [Benchmark]
    public double LookupStandard()
    {
        double sum = 0;
        foreach (var time in _queries)
            if (_standard.TryGetValue(time, out var value))
                sum += value;
        return sum;
    }

    [Benchmark]
    public double LookupCustom()
    {
        double sum = 0;
        foreach (var time in _queries)
            if (_custom.TryGetValue(time, out var value))
                sum += value;
        return sum;
    }

    [Benchmark]
    public object SumStandard() => TimeSeriesAggregation.Sum(_standard, Period.Day);

    [Benchmark]
    public object SumCustom() => _custom.Sum(_day);
}
