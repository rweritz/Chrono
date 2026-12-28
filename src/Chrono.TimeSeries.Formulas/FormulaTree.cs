using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Chrono.TimeSeries.Formulas;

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
    ImmutableArray<int> Offsets)
{
    internal const int MaxTokens = 2048;
    internal const int MaxDepth = 64;
    internal const int MaxDependencies = 100;

    internal static FormulaTree Restore(string canonicalJson, out Guid[] dependencies)
    {
        FormulaTree? tree;
        try
        {
            tree = JsonSerializer.Deserialize<FormulaTree>(canonicalJson);
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException)
        {
            throw Invalid();
        }
        if (tree?.LanguageVersion != FormulaEngine.LanguageVersion)
            throw new FormulaException(new("Unsupported formula language version.", 0, 0));
        if (tree.Nodes.IsDefaultOrEmpty || tree.Nodes.Length > MaxTokens || tree.Offsets.IsDefault ||
            tree.Nodes.Length != tree.Offsets.Length)
            throw Invalid();

        // Walk backwards through postorder before passing a persisted tree to
        // the evaluator. This rules out cycles, reused nodes and excessive depth.
        var ids = new HashSet<Guid>();
        int next = tree.Nodes.Length - 1;
        CheckNode(next, 1);
        if (next != -1 || ids.Count is 0 or > MaxDependencies)
            throw Invalid();
        dependencies = [.. ids.Order()];
        return tree;

        void CheckNode(int index, int depth)
        {
            if (index < 0 || index != next || depth > MaxDepth || tree.Offsets[index] < 0)
                throw Invalid();
            next--;
            switch (tree.Nodes[index])
            {
                case Literal literal when double.IsFinite(literal.Value):
                    break;
                case Reference reference:
                    ids.Add(reference.SeriesId);
                    break;
                case Unary { Operator: '+' or '-' } unary:
                    CheckNode(unary.Operand, depth + 1);
                    break;
                case Binary { Operator: '+' or '-' or '*' or '/' } binary:
                    CheckNode(binary.Right, depth + 1);
                    CheckNode(binary.Left, depth + 1);
                    break;
                case Rollup rollup when FormulaRollups.ParseFunction(rollup.Function) is not null &&
                    rollup.Target != Granularity.NonStandard && Enum.IsDefined(rollup.Target):
                    CheckNode(rollup.Operand, depth + 1);
                    break;
                default:
                    throw Invalid();
            }
        }

        static FormulaException Invalid() => new(new("Invalid canonical formula.", 0, 0));
    }
}
