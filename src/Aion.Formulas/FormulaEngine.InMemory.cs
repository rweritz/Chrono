namespace Aion.Formulas;

public sealed partial class FormulaEngine
{
    /// <summary>Registers a live input on a parameterless engine. Supply a stable ID to reuse persisted plans.</summary>
    public Guid Register(string alias, IReadOnlyTimeSeries<double> data, Guid? id = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        return Register(new FormulaBinding(id ?? Guid.NewGuid(), alias, data.Period), data);
    }

    /// <summary>Registers a live input and returns its stable ID. The binding period must match the data.</summary>
    /// <remarks>Checked engines require an explicit unit label, which may be empty.</remarks>
    public Guid Register(FormulaBinding binding, IReadOnlyTimeSeries<double> data)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(data);
        if (_registered is null)
            throw new InvalidOperationException("Register inputs on an in-memory FormulaEngine.");
        if (binding.Period != data.Period)
            throw new ArgumentException("The binding period must match the data.", nameof(binding));
        Registry.Add(binding);
        _registered.Add(binding.Id, data);
        return binding.Id;
    }

    internal IReadOnlyTimeSeries<double> Lookup(Guid id) =>
        _registered is null
            ? throw new InvalidOperationException("Provide a data resolver or a streaming data source.")
            : _registered[id];

    /// <summary>Compiles and evaluates an expression using the current in-memory inputs.</summary>
    public IReadOnlyTimeSeries<double> Evaluate(string expression, FormulaOptions? options = null,
        CancellationToken cancellationToken = default) =>
        Evaluate(Compile(expression, options), cancellationToken);

    /// <summary>Evaluates a compiled formula against this engine's live inputs.</summary>
    public IReadOnlyTimeSeries<double> Evaluate(CompiledFormula formula, CancellationToken cancellationToken = default) =>
        Evaluate(formula, Lookup, cancellationToken);

    /// <summary>Evaluates a formula over the ordered observations of each source series.</summary>
    public static IReadOnlyTimeSeries<double> Evaluate(CompiledFormula formula,
        Func<Guid, IReadOnlyTimeSeries<double>> resolve, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(formula);
        ArgumentNullException.ThrowIfNull(resolve);
        cancellationToken.ThrowIfCancellationRequested();
        var inputs = formula.Dependencies.ToDictionary(id => id, id =>
        {
            var data = resolve(id);
            if (data.Period != formula.InputPeriods[id])
                throw new ArgumentException($"The period of series '{id}' differs from its binding.", nameof(resolve));
            return data.GetPoints();
        });
        // Results arrive in order, sometimes with large gaps. Balanced storage
        // allocates populated pages and compacts completed blocks during the load.
        var result = formula.OutputPeriod == Granularity.NonStandard
            ? TimeSeries<double>.CreateIrregular()
            : TimeSeries<double>.Create(formula.OutputPeriod, TimeSeriesProfile.Balanced);
        var evaluator = new FormulaEvaluator(formula.Tree, formula.MissingValuePolicy);
        foreach (var point in evaluator.Run(inputs, cancellationToken, final: true, inMemory: true))
            result.Set(point.Timestamp, point.Value);
        return result;
    }
}
