using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Chrono.Workbench.Persistence;

public sealed record FormulaInput(Guid SeriesId, string FormulaName, string Unit, string Period, string Alignment);

public sealed record FormulaDiagnostic(string Message, int Start, int Length, DateTime? At = null);

public sealed class FormulaException(FormulaDiagnostic diagnostic) : Exception(diagnostic.Message)
{
    public FormulaDiagnostic Diagnostic { get; } = diagnostic;
}

public sealed record BoundFormula(string CanonicalJson, byte[] Hash, Guid[] Dependencies,
    string Unit, string Period, string Alignment);

public readonly record struct FormulaPoint(DateTime At, double Value);

// Store the tree in postorder. Child indices always point backwards, the root
// is last and the evaluator can reuse a single row of intermediate values.
[JsonDerivedType(typeof(Literal), "literal")]
[JsonDerivedType(typeof(Reference), "series")]
[JsonDerivedType(typeof(Unary), "unary")]
[JsonDerivedType(typeof(Binary), "binary")]
[JsonDerivedType(typeof(Rollup), "rollup")]
internal abstract record Expression;
internal sealed record Literal(double Value) : Expression;
internal sealed record Reference(Guid SeriesId) : Expression;
internal sealed record Unary(char Operator, int Operand) : Expression;
internal sealed record Binary(char Operator, int Left, int Right) : Expression;

internal sealed record FormulaTree(int LanguageVersion, ImmutableArray<Expression> Nodes,
    ImmutableArray<int> Offsets);

public static class FormulaEngine
{
    internal const int LanguageVersion = 1;

    public static BoundFormula Bind(string? expression, IReadOnlyCollection<FormulaInput> series,
        string? outputUnit, string policy = "Intersection")
    {
        expression ??= "";
        if (Encoding.UTF8.GetByteCount(expression) > 16 * 1024)
            throw new FormulaException(new("Limit the expression to 16 KiB.", 0, expression.Length));
        if (outputUnit is { Length: > 64 } || outputUnit?.Contains('\0') == true)
            throw new FormulaException(new("Supply a unit of up to 64 characters.", 0, expression.Length));
        CheckPolicy(policy);

        string? unit = string.IsNullOrWhiteSpace(outputUnit) ? null : outputUnit.Trim();
        var parser = new FormulaParser(expression, series, unit);
        var (tree, output, dependencies) = parser.Parse();

        // Spans belong to the entered text. Whitespace, redundant parentheses
        // and equivalent numeric spellings must not create another revision.
        byte[] hash = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            tree.LanguageVersion, tree.Nodes, policy, output.Unit, output.Period, output.Alignment
        }));
        return new BoundFormula(JsonSerializer.Serialize(tree), hash, dependencies,
            output.Unit, output.Period, output.Alignment);
    }

    public static IEnumerable<FormulaPoint> Evaluate(string canonicalJson,
        IReadOnlyDictionary<Guid, IEnumerable<FormulaPoint>> inputs, string policy, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        foreach (var point in Start(canonicalJson, policy).Run(inputs, token, final: true))
            yield return point;
    }

    internal static FormulaEvaluator Start(string canonicalJson, string policy)
    {
        CheckPolicy(policy);
        var tree = JsonSerializer.Deserialize<FormulaTree>(canonicalJson);
        if (tree?.LanguageVersion != LanguageVersion)
            throw new FormulaException(new("Unsupported formula language version.", 0, 0));
        return new FormulaEvaluator(tree, policy);
    }

    private static void CheckPolicy(string policy)
    {
        if (policy is not ("Intersection" or "UnionWithZero" or "Throw"))
            throw new FormulaException(new("Select Intersection, UnionWithZero or Throw.", 0, 0));
    }
}
