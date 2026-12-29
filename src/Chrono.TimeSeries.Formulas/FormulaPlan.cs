using System.Text.Json;

namespace Chrono.TimeSeries.Formulas;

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

    internal CompiledFormula(FormulaTree tree, Guid[] dependencies, MissingValuePolicy policy,
        FormulaShape output, byte[] hash) : base(tree, JsonSerializer.Serialize(tree), dependencies, policy)
    {
        _hash = hash;
        OutputUnit = output.Unit;
        OutputPeriod = output.Period;
        Alignment = output.Alignment;
    }

    /// <summary>SHA-256 of the bound expression, policy and output contract, excluding source offsets.</summary>
    public byte[] Hash => [.. _hash];

    /// <summary>Unit of the resulting series.</summary>
    public string OutputUnit { get; }

    /// <summary>Period of the resulting series.</summary>
    public Granularity OutputPeriod { get; }

    /// <summary>UTC for standard periods, otherwise Unrestricted.</summary>
    public string Alignment { get; }
}
