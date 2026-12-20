using Chrono.TimeSeries.Named;

namespace Chrono.TimeSeries.Formulas;

/// <summary>Defines derived series over a catalog and evaluates them in dependency order.</summary>
public sealed class CalculationGraph(SeriesCatalog<double> catalog)
{
    private sealed record Definition(SeriesDescriptor Series, CompiledFormula Formula);

    private readonly SeriesCatalog<double> _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
    private readonly Dictionary<Guid, Definition> _definitions = [];

    /// <summary>Creates a derived series or replaces its expression, preserving its identity, unit and period.</summary>
    public SeriesDescriptor Define(string name, string expression, FormulaOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (_catalog.TryGet(name, out _))
            throw new ArgumentException("A source series already has this name.", nameof(name));

        var available = new SeriesCatalog(_catalog.GetAll().Concat(_definitions.Values.Select(d => d.Series)));
        var formula = new FormulaEngine(available).Compile(expression, options);
        if (available.TryGet(name, out var series))
        {
            if (WouldCreateCycle(series.Id, formula.Dependencies,
                    id => _definitions.TryGetValue(id, out var input) ? input.Formula.Dependencies : []))
                throw new FormulaException(new("This definition creates a dependency cycle.", 0, expression.Length));
            if (series.Unit != formula.OutputUnit || series.Period != formula.OutputPeriod)
                throw new FormulaException(new("The result must match the series unit and period.", 0, expression.Length));
        }
        else
            series = new SeriesDescriptor(Guid.NewGuid(), name, name, formula.OutputUnit, formula.OutputPeriod);

        _definitions[series.Id] = new Definition(series, formula);
        return series;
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
        foreach (var source in _catalog.GetAll())
            if (_definitions.ContainsKey(source.Id))
                throw new InvalidOperationException($"A source now shares the derived series ID {source.Id}.");
        foreach (var derived in _definitions.Values)
            if (_catalog.TryGet(derived.Series.Name, out _))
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
            plan.Add(_definitions[id].Series);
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
    public IReadOnlyDictionary<string, IReadOnlySparseTimeSeries<double>> Calculate(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var results = new Dictionary<string, IReadOnlySparseTimeSeries<double>>(StringComparer.Ordinal);
        IReadOnlyTimeSeries<double> Resolve(Guid id) =>
            _definitions.TryGetValue(id, out var definition) ? results[definition.Series.Name] : _catalog.GetData(id);

        foreach (var series in Plan())
            results.Add(series.Name, FormulaEngine.Evaluate(_definitions[series.Id].Formula, Resolve, cancellationToken));
        return results;
    }
}
