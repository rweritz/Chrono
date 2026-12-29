using BenchmarkDotNet.Attributes;
using Chrono.TimeSeries.NodaTime;
using NodaTime;

namespace Chrono.TimeSeries.Benchmark;

/// <summary>Point access across the Unix epoch, including irregular keys with fractional seconds.</summary>
[MemoryDiagnoser]
public class InstantAccessBenchmarks
{
    public enum Layout { Performance, Balanced, MemoryEfficient, Irregular }

    [ParamsAllValues]
    public Layout Storage { get; set; }

    private Instant[] _keys = null!;
    private NodaTimeSeries<double> _series = null!;

    [GlobalSetup]
    public void Setup()
    {
        _keys = Enumerable.Range(-4380, 8760)
            .Select(i => Instant.FromUnixTimeTicks(i * TimeSpan.TicksPerHour + (Storage == Layout.Irregular ? i * 17L : 0)))
            .ToArray();
        _series = Insert();
    }

    [Benchmark]
    public NodaTimeSeries<double> Insert()
    {
        var series = Storage switch
        {
            Layout.Performance => NodaTimeSeries<double>.Create(Granularity.Hour),
            Layout.Balanced => NodaTimeSeries<double>.Create(Granularity.Hour, TimeSeriesProfile.Balanced),
            Layout.MemoryEfficient => NodaTimeSeries<double>.Create(Granularity.Hour, TimeSeriesProfile.MemoryEfficient),
            Layout.Irregular => NodaTimeSeries<double>.CreateIrregular(),
            _ => throw new ArgumentOutOfRangeException()
        };
        for (int i = 0; i < _keys.Length; i++)
            series[_keys[i]] = i;
        return series;
    }

    [Benchmark]
    public double Lookup()
    {
        double total = 0;
        foreach (var instant in _keys)
            total += _series[instant];
        return total;
    }

    [Benchmark]
    public double Enumerate()
    {
        double total = 0;
        foreach (var point in _series)
            total += point.Value;
        return total;
    }
}
