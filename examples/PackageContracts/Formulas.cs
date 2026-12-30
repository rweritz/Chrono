using Chrono;
using Chrono.Formulas;

var start = DateTimeOffset.UnixEpoch;
var load = TimeSeries<double>.Create(Granularity.Hour);
load[start] = 3;
var catalog = new SeriesCatalog<double>();
catalog.Add("load", "Load", "kW", load);
var engine = new FormulaEngine(catalog);
if (engine.Evaluate("load + load")[start] != 6)
    throw new Exception("Formula evaluation failed with the core catalog.");
