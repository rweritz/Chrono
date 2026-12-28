using BenchmarkDotNet.Attributes;

namespace Chrono.TimeSeries.Benchmark;

[MemoryDiagnoser]
public class CalendarPeriodBenchmarks : RegularScenario
{
    [Params(120, 1200, 12000)]
    public int Months { get; set; }

    private Action _truncateInsert = null!;
    private Action _truncateLookup = null!;

    [GlobalSetup]
    public void Setup()
    {
        Data = new ProfileWorkload(new ProfileShape("Monthly", Span: Months, Run: 6, Period: Granularity.Month), Profile);
        var operations = Data.Operations().ToDictionary(o => o.Name);
        _truncateInsert = operations["TruncateInsert"].Run;
        _truncateLookup = operations["TruncateLookup"].Run;
    }

    [Benchmark] public TimeSeries<double> OrderedInsert() => Data.OrderedInsert();
    [Benchmark] public TimeSeries<double> RandomInsert() => Data.RandomInsert();
    [Benchmark] public double OrderedLookup() => Data.OrderedLookup();
    [Benchmark] public double RandomLookup() => Data.RandomLookup();
    [Benchmark] public void TruncateInsert() => _truncateInsert();
    [Benchmark] public void TruncateLookup() => _truncateLookup();
    [Benchmark] public TimeSeries<double> BinaryAdd() => TimeSeriesMath.Add(Data.Source, Data.Right);
    [Benchmark] public TimeSeries<double> AggregateSum() => TimeSeriesAggregation.Sum(Data.Source, Granularity.Year);
    [Benchmark] public TimeSeries<int> AggregateCount() => TimeSeriesAggregation.Count(Data.Source, Granularity.Year);
    [Benchmark] public TimeSeries<double> Resample() => TimeSeriesAggregation.Resample(Data.Source, Granularity.Day);
}
