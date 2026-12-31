using BenchmarkDotNet.Attributes;

namespace Aion.Benchmark;

[MemoryDiagnoser]
public class CalendarPeriodBenchmarks : RegularScenario
{
    [Params(120, 1200, 12000)]
    public int Months { get; set; }

    private Action _floorInsert = null!;
    private Action _floorLookup = null!;

    [GlobalSetup]
    public void Setup()
    {
        Data = new ProfileWorkload(new ProfileShape("Monthly", Span: Months, Run: 6, Granularity: Granularity.Month), Profile);
        var operations = Data.Operations().ToDictionary(o => o.Name);
        _floorInsert = operations["FloorInsert"].Run;
        _floorLookup = operations["FloorLookup"].Run;
    }

    [Benchmark] public TimeSeries<double> OrderedInsert() => Data.OrderedInsert();
    [Benchmark] public TimeSeries<double> RandomInsert() => Data.RandomInsert();
    [Benchmark] public double OrderedLookup() => Data.OrderedLookup();
    [Benchmark] public double RandomLookup() => Data.RandomLookup();
    [Benchmark] public void FloorInsert() => _floorInsert();
    [Benchmark] public void FloorLookup() => _floorLookup();
    [Benchmark] public TimeSeries<double> BinaryAdd() => TimeSeriesMath.Add(Data.Source, Data.Right);
    [Benchmark] public TimeSeries<double> AggregateSum() => TimeSeriesAggregation.Sum(Data.Source, Granularity.Year);
    [Benchmark] public TimeSeries<int> AggregateCount() => TimeSeriesAggregation.Count(Data.Source, Granularity.Year);
    [Benchmark] public TimeSeries<double> Resample() => TimeSeriesAggregation.Resample(Data.Source, Granularity.Day);
}
