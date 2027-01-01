using BenchmarkDotNet.Attributes;

namespace Aion.Formulas.Benchmark;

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
        _engine = new FormulaEngine(checkUnits: true);
        var demand = TimeSeries<double>.Create(Granularity.Hour);
        var generation = TimeSeries<double>.Create(Granularity.Hour, TimeSeriesProfile.Balanced);
        for (int i = 0; i < Hours; i++)
        {
            var at = DateTimeOffset.UnixEpoch.AddHours(i);
            demand[at] = 100 + i % 24;
            if (i % 7 != 0)
                generation[at] = i % 12;
        }

        var load = _engine.Register(new FormulaBinding(Guid.NewGuid(), "load", demand.Granularity, "kW"), demand);
        var solar = _engine.Register(new FormulaBinding(Guid.NewGuid(), "solar", generation.Granularity, "kW"), generation);
        _inputs = new Dictionary<Guid, IEnumerable<TimeSeriesPoint<double>>>
        {
            [load] = demand.GetUtcPoints(),
            [solar] = generation.GetUtcPoints()
        };
        _formula = _engine.Compile(Expression);
    }

    [Benchmark]
    public CompiledFormula Compile() => _engine.Compile(Expression);

    [Benchmark]
    public int StreamDailyAverages() => FormulaEngine.Evaluate(_formula, _inputs).Count();

    [Benchmark]
    public IReadOnlyTimeSeries<double> MaterializeDailyAverages() => _engine.Evaluate(_formula);
}
