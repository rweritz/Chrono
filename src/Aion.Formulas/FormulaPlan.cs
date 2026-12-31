using System.Text.Json;

namespace Aion.Formulas;

/// <summary>A reusable plan bound to stable series IDs. Evaluation state is local to each enumeration.</summary>
public class FormulaPlan
{
    private readonly Guid[] _dependencies;

    internal FormulaPlan(FormulaTree tree, string canonicalJson, Guid[] dependencies, MissingValuePolicy policy)
    {
        Tree = tree;
        CanonicalJson = canonicalJson;
        _dependencies = dependencies;
        MissingValuePolicy = policy;
    }

    internal FormulaTree Tree { get; }

    /// <summary>Versioned expression tree including source offsets. Persist the missing-value policy separately.</summary>
    public string CanonicalJson { get; }

    /// <summary>A snapshot of the distinct input IDs in sorted order.</summary>
    public Guid[] Dependencies => [.. _dependencies];

    /// <summary>How binary operations handle missing values.</summary>
    public MissingValuePolicy MissingValuePolicy { get; }
}

/// <summary>A plan with the output contract and identity inferred during compilation.</summary>
public sealed class CompiledFormula : FormulaPlan
{
    private readonly byte[] _hash;

    internal IReadOnlyDictionary<Guid, Granularity> InputPeriods { get; }

    internal CompiledFormula(FormulaTree tree, IReadOnlyDictionary<Guid, Granularity> inputPeriods, MissingValuePolicy policy,
        FormulaShape output, byte[] hash) : base(tree, JsonSerializer.Serialize(tree), [.. inputPeriods.Keys.Order()], policy)
    {
        InputPeriods = inputPeriods;
        _hash = hash;
        OutputUnit = output.Unit;
        OutputGranularity = output.Granularity;
        Alignment = output.Alignment;
    }

    /// <summary>SHA-256 of the bound expression, policy and output contract, excluding source offsets.</summary>
    public byte[] Hash => [.. _hash];

    /// <summary>Unit of the resulting series.</summary>
    public string OutputUnit { get; }

    /// <summary>Granularity of the resulting series.</summary>
    public Granularity OutputGranularity { get; }

    /// <summary>UTC for regular grids, otherwise Unrestricted.</summary>
    public string Alignment { get; }
}
