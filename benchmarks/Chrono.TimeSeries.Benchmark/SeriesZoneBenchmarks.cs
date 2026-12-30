using BenchmarkDotNet.Attributes;
using Chrono.TimeSeries.NodaTime;
using NodaTime;
using static Chrono.TimeSeries.Benchmark.InstantAccessBenchmarks;

namespace Chrono.TimeSeries.Benchmark;

/// <summary>One elapsed year including both Berlin transitions. Irregular keys have subsecond precision.</summary>
[MemoryDiagnoser]
public class SeriesZoneBenchmarks
{
    [ParamsAllValues]
    public Layout Storage { get; set; }

    private DateTimeOffset[] _dates = null!;
    private Instant[] _instants = null!;
    private TimeSeries<double> _native = null!;
    private NodaTimeSeries<double> _noda = null!;
    private TimeSeries<double> _nativeBerlin = null!;
    private NodaTimeSeries<double> _nodaBerlin = null!;
    private Granularity _period;
    private TimeSeriesProfile _profile;

    [GlobalSetup]
    public void Setup()
    {
        _period = Storage == Layout.Irregular ? Granularity.NonStandard : Granularity.Hour;
        _profile = Storage == Layout.Irregular ? TimeSeriesProfile.Performance : Enum.Parse<TimeSeriesProfile>(Storage.ToString());
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        _dates = Enumerable.Range(0, 8760)
            .Select(i => start.AddHours(i).AddTicks(Storage == Layout.Irregular ? i * 17L : 0)).ToArray();
        _instants = _dates.Select(Instant.FromDateTimeOffset).ToArray();
        _native = NativeInsert();
        _noda = NodaInsert();
        _nativeBerlin = TimeSeries<double>.Create(_period, _profile, timeZone: TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"));
        _nodaBerlin = NodaTimeSeries<double>.Create(_period, _profile, timeZone: DateTimeZoneProviders.Tzdb["Europe/Berlin"]);
        for (int i = 0; i < _dates.Length; i++)
        {
            _nativeBerlin[_dates[i]] = i;
            _nodaBerlin[_instants[i]] = i;
        }
    }

    [Benchmark]
    public TimeSeries<double> NativeInsert()
    {
        var series = TimeSeries<double>.Create(_period, _profile);
        for (int i = 0; i < _dates.Length; i++)
            series[_dates[i]] = i;
        return series;
    }

    [Benchmark]
    public NodaTimeSeries<double> NodaInsert()
    {
        var series = NodaTimeSeries<double>.Create(_period, _profile);
        for (int i = 0; i < _instants.Length; i++)
            series[_instants[i]] = i;
        return series;
    }

    [Benchmark] public TimeSeries<double> NativeAdd() => _native + _native;
    [Benchmark] public NodaTimeSeries<double> NodaAdd() => _noda + _noda;

    [Benchmark]
    public double NativeLookup()
    {
        double total = 0;
        foreach (var date in _dates)
            total += _native[date];
        return total;
    }

    [Benchmark]
    public double NodaLookup()
    {
        double total = 0;
        foreach (var instant in _instants)
            total += _noda[instant];
        return total;
    }

    [Benchmark]
    public double NativeUtc()
    {
        double total = 0;
        foreach (var point in _native.GetUtcPoints())
            total += point.Value;
        return total;
    }

    [Benchmark]
    public double NodaInstant()
    {
        double total = 0;
        foreach (var point in _noda.GetPoints())
            total += point.Value;
        return total;
    }

    [Benchmark]
    public double NativeValues()
    {
        double total = 0;
        foreach (var value in _native.GetValues())
            total += value;
        return total;
    }

    [Benchmark]
    public double NodaValues()
    {
        double total = 0;
        foreach (var value in _noda.GetValues())
            total += value;
        return total;
    }

    [Benchmark]
    public long NativeBerlin()
    {
        long ticks = 0;
        foreach (var point in _nativeBerlin.GetPoints())
            ticks += point.Timestamp.Offset.Ticks;
        return ticks;
    }

    [Benchmark]
    public long NodaBerlin()
    {
        long ticks = 0;
        foreach (var point in _nodaBerlin.GetZonedPoints())
            ticks += point.Timestamp.Offset.Ticks;
        return ticks;
    }
}
