namespace Aion.Formulas;

public sealed partial class FormulaEngine
{
    /// <summary>Registers a live input on a parameterless engine. Supply a stable ID to reuse persisted plans.</summary>
    public Guid Register(string alias, IReadOnlyTimeSeries<double> data, Guid? id = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (_registered is null)
            throw new InvalidOperationException("Register inputs on a parameterless FormulaEngine.");
        var binding = new FormulaBinding(id ?? Guid.NewGuid(), alias, data.Granularity);
        ((FormulaRegistry)Resolver).Add(binding);
        _registered.Add(binding.Id, data);
        return binding.Id;
    }

    internal Func<Guid, IReadOnlyTimeSeries<double>> Lookup => _lookup ??
        throw new InvalidOperationException("Provide a double series catalog, a data resolver or a streaming data source.");

    /// <summary>Compiles and evaluates an expression using the current in-memory inputs.</summary>
    public IReadOnlyTimeSeries<double> Evaluate(string expression, FormulaOptions? options = null,
        CancellationToken cancellationToken = default) =>
        Evaluate(Compile(expression, options), cancellationToken);

    /// <summary>Evaluates a compiled formula against this engine's in-memory catalog.</summary>
    public IReadOnlyTimeSeries<double> Evaluate(CompiledFormula formula, CancellationToken cancellationToken = default) =>
        Evaluate(formula, Lookup, cancellationToken);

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
        var result = formula.OutputGranularity == Granularity.NonStandard
            ? TimeSeries<double>.CreateIrregular()
            : TimeSeries<double>.Create(formula.OutputGranularity, TimeSeriesProfile.Balanced);
        var evaluator = new FormulaEvaluator(formula.Tree, formula.MissingValuePolicy);
        foreach (var point in evaluator.Run(inputs, cancellationToken, final: true, inMemory: true))
            result.Set(point.Timestamp, point.Value);
        return result;
    }
}
