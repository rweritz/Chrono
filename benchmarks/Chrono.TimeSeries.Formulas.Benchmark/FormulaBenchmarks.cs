using BenchmarkDotNet.Attributes;
using Chrono.TimeSeries.Named;

namespace Chrono.TimeSeries.Formulas.Benchmark;

[MemoryDiagnoser]
public class FormulaBenchmarks
{
    private const string Expression = "average(load - solar, 1d)";
    private FormulaEngine _engine = null!;
    private CompiledFormula _formula = null!;
    private IReadOnlyDictionary<Guid, IEnumerable<TimeSeriesPoint<double>>> _inputs = null!;

    [Params(8_760, 87_600)]
    public int Hours { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        var catalog = new SeriesCatalog<double>();
        var demand = TimeSeries<double>.Create(Granularity.Hour);
        var generation = TimeSeries<double>.Create(Granularity.Hour, TimeSeriesProfile.Balanced);
        for (int i = 0; i < Hours; i++)
        {
            var at = DateTimeOffset.UnixEpoch.AddHours(i);
            demand[at] = 100 + i % 24;
            if (i % 7 != 0)
                generation[at] = i % 12;
        }

        var load = catalog.Add("load", "Demand", "kW", demand);
        var solar = catalog.Add("solar", "Solar production", "kW", generation);
        _inputs = new Dictionary<Guid, IEnumerable<TimeSeriesPoint<double>>>
        {
            [load.Id] = demand.GetPoints(),
            [solar.Id] = generation.GetPoints()
        };
        _engine = new FormulaEngine(catalog);
        _formula = _engine.Compile(Expression);
    }

    [Benchmark]
    public CompiledFormula Compile() => _engine.Compile(Expression);

    [Benchmark]
    public int StreamDailyAverages() => FormulaEngine.Evaluate(_formula, _inputs).Count();

    [Benchmark]
    public IReadOnlyTimeSeries<double> MaterializeDailyAverages() => _engine.Evaluate(_formula);
}
