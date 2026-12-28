using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Chrono.TimeSeries.Named;
using Point = Chrono.TimeSeries.TimeSeriesPoint<double>;

namespace Chrono.TimeSeries.Formulas;

/// <summary>Configures missing operands and the result unit, required for checked series products and quotients.</summary>
public sealed record FormulaOptions(MissingValuePolicy MissingValuePolicy = MissingValuePolicy.Intersection,
    string? OutputUnit = null);

/// <summary>Describes a failure at a zero-based source span and optionally a UTC timestamp.</summary>
public sealed record FormulaDiagnostic(string Message, int Start, int Length, DateTime? At = null);

/// <summary>Reports a compilation or evaluation failure.</summary>
public sealed class FormulaException(FormulaDiagnostic diagnostic) : Exception(diagnostic.Message)
{
    /// <summary>The source span and details of the failure.</summary>
    public FormulaDiagnostic Diagnostic { get; } = diagnostic;
}

/// <summary>Compiles arithmetic and rollups against a catalog and evaluates plans over ordered points.</summary>
public sealed partial class FormulaEngine
{
    internal IFormulaResolver Resolver { get; }
    private readonly bool _checkUnits;
    private readonly Dictionary<Guid, IReadOnlyTimeSeries<double>>? _registered;
    private readonly Func<Guid, IReadOnlyTimeSeries<double>>? _lookup;

    /// <summary>Creates an in-memory engine with unit checks disabled.</summary>
    public FormulaEngine() : this(new FormulaRegistry(), false)
    {
        _registered = [];
        _lookup = id => _registered[id];
    }

    /// <summary>Uses the live Named catalog with unit checks enabled, even for empty labels.</summary>
    public FormulaEngine(ISeriesCatalog catalog)
        : this(new CatalogResolver(catalog ?? throw new ArgumentNullException(nameof(catalog))), true)
    {
        if (catalog is ISeriesDataLookup<double> data)
            _lookup = data.GetData;
    }

    private FormulaEngine(IFormulaResolver resolver, bool checkUnits)
    {
        Resolver = resolver;
        _checkUnits = checkUnits;
    }

    /// <summary>Indexes bindings for compilation without points. Checked bindings require a non-null unit.</summary>
    public static FormulaEngine FromBindings(IEnumerable<FormulaBinding> bindings, bool checkUnits = false)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        var registry = new FormulaRegistry();
        foreach (var binding in bindings)
        {
            ArgumentNullException.ThrowIfNull(binding);
            if (checkUnits && binding.Unit is null)
                throw new ArgumentException("Checked bindings require a unit label.", nameof(bindings));
            registry.Add(binding);
        }
        return new FormulaEngine(registry, checkUnits);
    }

    internal const int LanguageVersion = 1;

    /// <summary>Resolves series by name, checks grids and configured unit rules, and creates a reusable execution plan.</summary>
    public CompiledFormula Compile(string expression, FormulaOptions? options = null) =>
        Compile(expression, options, Resolver.Resolve);

    internal CompiledFormula Compile(string expression, FormulaOptions? options, Func<string, FormulaBinding?> resolve)
    {
        expression ??= "";
        if (Encoding.UTF8.GetByteCount(expression) > 16 * 1024)
            throw new FormulaException(new("Limit the expression to 16 KiB.", 0, expression.Length));
        var outputUnit = options?.OutputUnit;
        if (outputUnit is { Length: > 64 } || outputUnit?.Contains('\0') == true)
            throw new FormulaException(new("Supply a unit of up to 64 characters.", 0, expression.Length));
        var policy = options?.MissingValuePolicy ?? MissingValuePolicy.Intersection;
        CheckPolicy(policy);

        string? unit = string.IsNullOrWhiteSpace(outputUnit) ? null : outputUnit.Trim();
        var parser = new FormulaParser(expression, resolve, unit, _checkUnits);
        var (tree, output, dependencies) = parser.Parse();

        // Spans belong to the entered text. Whitespace, redundant parentheses
        // and equivalent numeric spellings must not create another revision.
        // Keep v1's property order, casing and string encodings for persisted hashes.
        byte[] hash = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            tree.LanguageVersion, tree.Nodes, policy = policy.ToString(),
            output.Unit, Period = output.Period.ToString(), output.Alignment
        }));
        return new CompiledFormula(tree, dependencies, policy, output, hash);
    }

    /// <summary>Restores a saved execution plan by ID without resolving names against the current catalog.</summary>
    public static FormulaPlan Restore(string canonicalJson, MissingValuePolicy policy)
    {
        CheckPolicy(policy);
        var tree = FormulaTree.Restore(canonicalJson, out var dependencies);
        return new FormulaPlan(tree, canonicalJson, dependencies, policy);
    }

    /// <summary>Streams UTC results from one ascending point sequence per dependency.</summary>
    public static IEnumerable<Point> Evaluate(FormulaPlan formula,
        IReadOnlyDictionary<Guid, IEnumerable<Point>> inputs, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(formula);
        ArgumentNullException.ThrowIfNull(inputs);
        cancellationToken.ThrowIfCancellationRequested();
        var evaluator = new FormulaEvaluator(formula.Tree, formula.MissingValuePolicy);
        foreach (var point in evaluator.Run(inputs, cancellationToken, final: true))
            yield return point;
    }

    /// <summary>
    /// Streams UTC results over the source's half-open input range [from, to).
    /// Open rollup buckets span batches and are flushed at end of input.
    /// </summary>
    public static async IAsyncEnumerable<Point> EvaluateAsync(FormulaPlan formula,
        ISeriesDataSource<double> source, DateTimeOffset? from = null, DateTimeOffset? to = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(formula);
        ArgumentNullException.ThrowIfNull(source);
        cancellationToken.ThrowIfCancellationRequested();
        var evaluator = new FormulaEvaluator(formula.Tree, formula.MissingValuePolicy);
        await foreach (var batch in source.ReadAsync(formula.Dependencies, from, to, cancellationToken)
                           .ConfigureAwait(false))
        {
            foreach (var point in evaluator.Run(batch.Inputs, cancellationToken))
                yield return point;
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (evaluator.Finish() is { } last)
            yield return last;
    }

    private static void CheckPolicy(MissingValuePolicy policy)
    {
        if (!Enum.IsDefined(policy))
            throw new FormulaException(new("Select Intersection, UnionWithZero or Throw.", 0, 0));
    }
}
