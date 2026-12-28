using Chrono.TimeSeries.Named;

namespace Chrono.TimeSeries.Formulas;

/// <summary>Defines derived series over a catalog and evaluates them in dependency order.</summary>
public sealed class CalculationGraph
{
    private sealed record Definition(FormulaBinding Series, CompiledFormula Formula);

    private readonly FormulaEngine _engine;
    private readonly Dictionary<string, FormulaBinding> _derived = new(StringComparer.Ordinal);

    /// <summary>Creates a graph using checked Named inputs.</summary>
    public CalculationGraph(SeriesCatalog<double> catalog) : this(new FormulaEngine(catalog)) { }

    /// <summary>Uses the engine's live aliases, data lookup and unit mode.</summary>
    public CalculationGraph(FormulaEngine engine) =>
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));

    // Keep the original public graph contract at the boundary.
    private static SeriesDescriptor Describe(FormulaBinding series) =>
        new(series.Id, series.Name, series.Name, series.Unit ?? "", series.Period);

    private readonly Dictionary<Guid, Definition> _definitions = [];

    /// <summary>Creates a derived series or replaces its expression, preserving its identity, unit and period.</summary>
    public SeriesDescriptor Define(string name, string expression, FormulaOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (_engine.Resolver.Resolve(name) is not null)
            throw new ArgumentException("A source series already has this name.", nameof(name));

        FormulaBinding? Resolve(string alias) => _derived.GetValueOrDefault(alias) ?? _engine.Resolver.Resolve(alias);
        var formula = _engine.Compile(expression, options, Resolve);
        if (_derived.TryGetValue(name, out var series))
        {
            if (WouldCreateCycle(series.Id, formula.Dependencies,
                    id => _definitions.TryGetValue(id, out var input) ? input.Formula.Dependencies : []))
                throw new FormulaException(new("This definition creates a dependency cycle.", 0, expression.Length));
            if (series.Unit != formula.OutputUnit || series.Period != formula.OutputPeriod)
                throw new FormulaException(new("The result must match the series unit and period.", 0, expression.Length));
        }
        else
        {
            series = new FormulaBinding(Guid.NewGuid(), name, formula.OutputPeriod, formula.OutputUnit);
            _derived.Add(name, series);
        }

        _definitions[series.Id] = new Definition(series, formula);
        return Describe(series);
    }

    /// <summary>Checks whether any proposed input depends directly or transitively on the target.</summary>
    public static bool WouldCreateCycle(Guid target, IEnumerable<Guid> dependencies,
        Func<Guid, IEnumerable<Guid>> getDependencies)
    {
        var pending = new Stack<Guid>(dependencies);
        var visited = new HashSet<Guid>();
        while (pending.TryPop(out Guid id))
        {
            if (id == target)
                return true;
            if (visited.Add(id))
                foreach (Guid input in getDependencies(id))
                    pending.Push(input);
        }
        return false;
    }

    /// <summary>Lists all derived series once, after their derived inputs.</summary>
    public IReadOnlyList<SeriesDescriptor> Plan()
    {
        foreach (var id in _engine.Resolver.Ids)
            if (_definitions.ContainsKey(id))
                throw new InvalidOperationException($"A source now shares the derived series ID {id}.");
        foreach (var derived in _definitions.Values)
            if (_engine.Resolver.Resolve(derived.Series.Name) is not null)
                throw new InvalidOperationException($"A source now shares the derived series name '{derived.Series.Name}'.");

        var consumers = _definitions.Values
            .SelectMany(d => d.Formula.Dependencies, (d, input) => (Input: input, Output: d.Series.Id))
            .ToLookup(edge => edge.Input, edge => edge.Output);
        var remaining = _definitions.ToDictionary(pair => pair.Key,
            pair => pair.Value.Formula.Dependencies.Count(_definitions.ContainsKey));
        var ready = new Queue<Guid>(remaining.Keys.Where(id => remaining[id] == 0));

        var plan = new List<SeriesDescriptor>(_definitions.Count);
        while (ready.TryDequeue(out Guid id))
        {
            plan.Add(Describe(_definitions[id].Series));
            foreach (Guid output in consumers[id])
                if (--remaining[output] == 0)
                    ready.Enqueue(output);
        }
        return plan;
    }

    /// <summary>Lists changed derived series and all transitive consumers of changed inputs, in calculation order.</summary>
    public IReadOnlyList<SeriesDescriptor> PlanAffected(IEnumerable<Guid> changedSeries)
    {
        var affected = changedSeries.ToHashSet();
        var plan = new List<SeriesDescriptor>();
        foreach (var series in Plan())
        {
            if (affected.Contains(series.Id) || _definitions[series.Id].Formula.Dependencies.Any(affected.Contains))
            {
                affected.Add(series.Id);
                plan.Add(series);
            }
        }
        return plan;
    }

    /// <summary>Evaluates every definition once using the current source data.</summary>
    public IReadOnlyDictionary<string, IReadOnlyTimeSeries<double>> Calculate(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var results = new Dictionary<string, IReadOnlyTimeSeries<double>>(StringComparer.Ordinal);
        IReadOnlyTimeSeries<double> Resolve(Guid id) =>
            _definitions.TryGetValue(id, out var definition) ? results[definition.Series.Name] : _engine.Lookup(id);

        foreach (var series in Plan())
            results.Add(series.Name, FormulaEngine.Evaluate(_definitions[series.Id].Formula, Resolve, cancellationToken));
        return results;
    }
}
