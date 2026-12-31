using Aion;
using Aion.Formulas;

var start = DateTimeOffset.UnixEpoch;
var load = TimeSeries<double>.Create(Granularity.Hour);
load[start] = 3;
var input = load.WithMetadata(new { DeviceId = "Plant A/42", Unit = "kW" });
var engine = new FormulaEngine();
engine.Register("load", input);
if (engine.Evaluate("load * load")[start] != 9)
    throw new Exception("Application metadata unexpectedly affected evaluation.");

var id = Guid.NewGuid();
var binding = new FormulaBinding(id, "load", granularity: input.Granularity, unit: input.Metadata.Unit);
var checkedEngine = new FormulaEngine(checkUnits: true);
checkedEngine.Register(binding, input);
var graph = new CalculationGraph(checkedEngine);
FormulaBinding total = graph.Define("total", "load + load");
if (total.Granularity != Granularity.Hour || total.Unit != "kW" || graph.PlanAffected([id]).Single() != total || graph.Calculate()["total"][start] != 6)
    throw new Exception("Checked formula evaluation failed.");
