using Chrono.TimeSeries.Named;

namespace Chrono.TimeSeries.Formulas;

public sealed partial class FormulaEngine
{
    /// <summary>Compiles and evaluates an expression using the data in a double series catalog.</summary>
    public IReadOnlyTimeSeries<double> Evaluate(string expression, FormulaOptions? options = null,
        CancellationToken cancellationToken = default) =>
        Evaluate(Compile(expression, options), cancellationToken);

    /// <summary>Evaluates a compiled formula against this engine's in-memory catalog.</summary>
    public IReadOnlyTimeSeries<double> Evaluate(CompiledFormula formula, CancellationToken cancellationToken = default)
    {
        if (_catalog is not SeriesCatalog<double> memory)
            throw new InvalidOperationException("Provide a double series catalog, a data resolver or a streaming data source.");
        return Evaluate(formula, memory.GetData, cancellationToken);
    }

    /// <summary>Evaluates a formula over the ordered observations of each source series.</summary>
    public static IReadOnlyTimeSeries<double> Evaluate(CompiledFormula formula,
        Func<Guid, IReadOnlyTimeSeries<double>> resolve, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(formula);
        ArgumentNullException.ThrowIfNull(resolve);
        cancellationToken.ThrowIfCancellationRequested();
        var inputs = formula.Dependencies.ToDictionary(id => id, id => resolve(id).GetPoints());
        // Results arrive in order, sometimes with large gaps. Balanced storage
        // allocates populated pages and compacts completed blocks during the load.
        var result = formula.OutputPeriod == Period.NonStandard
            ? TimeSeries<double>.CreateIrregular()
            : TimeSeries<double>.Create(formula.OutputPeriod, TimeSeriesProfile.Balanced);
        var evaluator = new FormulaEvaluator(formula.Tree, formula.MissingValuePolicy);
        foreach (var point in evaluator.Run(inputs, cancellationToken, final: true, inMemory: true))
            result.Set(point.Timestamp, point.Value);
        return result;
    }
}
