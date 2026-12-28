using BenchmarkDotNet.Attributes;
using Chrono.TimeSeries.NodaTime;
using NodaTime;

namespace Chrono.TimeSeries.Benchmark;

/// <summary>One UTC year of hourly data, with both Berlin transitions in the input.</summary>
[MemoryDiagnoser]
public class TimestampApiBenchmarks
{
    [Params(TimeSeriesProfile.Performance, TimeSeriesProfile.Balanced, TimeSeriesProfile.MemoryEfficient)]
    public TimeSeriesProfile Profile { get; set; }

    [Params(1, 2)]
    public int Stride { get; set; }

    private DateTimeOffset[] _dates = null!;
    private TimeSeries<double> _native = null!;
    private TimeSeries<double> _otherNative = null!;
    private Instant[] _instants = null!;
    private NodaTimeSeries<double> _noda = null!;
    private NodaTimeSeries<double> _otherNoda = null!;
    private TimeZoneInfo _nativeZone = null!;
    private DateTimeZone _nodaZone = null!;
    private AggregationPlan _nativePlan = null!;
    private AggregationPlan _nodaPlan = null!;

    [GlobalSetup]
    public void Setup()
    {
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        _dates = Enumerable.Range(0, 365 * 24 / Stride).Select(i => start.AddHours(i * Stride)).ToArray();
        _native = NativeInsert();
        _otherNative = NativeInsert();
        _instants = _dates.Select(Instant.FromDateTimeOffset).ToArray();
        _noda = NodaInsert();
        _otherNoda = NodaInsert();
        _nativeZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
        _nodaZone = DateTimeZoneProviders.Tzdb["Europe/Berlin"];
        _nativePlan = NativePlan();
        _nodaPlan = NodaPlan();
    }

    [Benchmark]
    public TimeSeries<double> NativeInsert()
    {
        var series = TimeSeries<double>.Create(Granularity.Hour, Profile);
        for (int i = 0; i < _dates.Length; i++)
            series[_dates[i]] = i;
        return series;
    }

    [Benchmark]
    public double NativeLookup()
    {
        double total = 0;
        foreach (var date in _dates)
            total += _native[date];
        return total;
    }

    [Benchmark] public TimeSeries<double> NativeScalarAdd() => _native + 1d;
    [Benchmark] public TimeSeries<double> NativeSeriesAdd() => _native + _otherNative;
    [Benchmark] public TimeSeries<double> NativeUtcSum() => _native.Sum(Granularity.Day);
    [Benchmark] public TimeSeries<double> NativeZonedSum() => _native.Sum(Granularity.Day, _nativeZone);
    [Benchmark] public AggregationPlan NativePlan() => _native.CreateAggregationPlan(Granularity.Day, _nativeZone);
    [Benchmark] public TimeSeries<double> NativeReusePlan() => _otherNative.Sum(_nativePlan);
    [Benchmark] public NodaTimeSeries<double> NativeView() => _native.AsNodaTimeSeries();
    [Benchmark] public NodaTimeSeries<double> NativeCopy() => _native.ToNodaTimeSeries();

    [Benchmark]
    public NodaTimeSeries<double> NodaInsert()
    {
        var series = NodaTimeSeries<double>.Create(Granularity.Hour, Profile);
        for (int i = 0; i < _instants.Length; i++)
            series[_instants[i]] = i;
        return series;
    }

    [Benchmark]
    public double NodaLookup()
    {
        double total = 0;
        foreach (var instant in _instants)
            total += _noda[instant];
        return total;
    }

    [Benchmark] public NodaTimeSeries<double> NodaScalarAdd() => _noda + 1d;
    [Benchmark] public NodaTimeSeries<double> NodaSeriesAdd() => _noda + _otherNoda;
    [Benchmark] public NodaTimeSeries<double> NodaUtcSum() => _noda.Sum(Granularity.Day);
    [Benchmark] public NodaTimeSeries<double> NodaZonedSum() => _noda.Sum(Granularity.Day, _nodaZone);
    [Benchmark] public AggregationPlan NodaPlan() => _noda.CreateAggregationPlan(Granularity.Day, _nodaZone);
    [Benchmark] public NodaTimeSeries<double> NodaReusePlan() => _otherNoda.Sum(_nodaPlan);
    [Benchmark] public TimeSeries<double> NodaView() => _noda.AsDateTimeOffsetSeries();
    [Benchmark] public TimeSeries<double> NodaCopy() => _noda.ToDateTimeOffsetSeries();
}
