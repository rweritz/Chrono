namespace Aion.Formulas;

/// <summary>Information needed to bind a formula alias without reading observations.</summary>
public sealed record FormulaBinding
{
    /// <summary>Creates a binding with a stable ID and an optional unit label for checked engines.</summary>
    public FormulaBinding(Guid id, string name, Granularity granularity, string? unit = null)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(id, Guid.Empty);
        if (!IsValidName(name))
            throw new ArgumentException("Expected a formula alias matching [a-z][a-z0-9_]*.", nameof(name));
        if (!Enum.IsDefined(granularity))
            throw new ArgumentOutOfRangeException(nameof(granularity));
        Id = id;
        Name = name;
        Granularity = granularity;
        Unit = unit;
    }

    /// <summary>Stable identity used in compiled plans.</summary>
    public Guid Id { get; }
    /// <summary>Case-sensitive formula alias.</summary>
    public string Name { get; }
    /// <summary>Grid of the source observations.</summary>
    public Granularity Granularity { get; }
    /// <summary>Optional unit label. An empty label is valid in checked mode.</summary>
    public string? Unit { get; }
    /// <summary>UTC for regular grids and Unrestricted for irregular instants.</summary>
    public string Alignment => Granularity == Granularity.NonStandard ? "Unrestricted" : "UTC";

    /// <summary>Checks for a lowercase ASCII letter followed by lowercase ASCII letters, digits or underscores.</summary>
    private static bool IsValidName(string? name) =>
        !string.IsNullOrEmpty(name) && char.IsAsciiLetterLower(name[0]) &&
        name.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '_');
}

internal sealed class FormulaRegistry(bool checkUnits)
{
    private readonly Dictionary<string, FormulaBinding> _aliases = new(StringComparer.Ordinal);
    private readonly HashSet<Guid> _ids = [];

    public bool CheckUnits { get; } = checkUnits;
    public FormulaBinding? Resolve(string name) => _aliases.GetValueOrDefault(name);
    public IEnumerable<Guid> Ids => _ids;

    public void Add(FormulaBinding binding)
    {
        ArgumentNullException.ThrowIfNull(binding);
        if (CheckUnits && binding.Unit is null)
            throw new ArgumentException("Checked bindings require a unit label.", nameof(binding));
        if (_ids.Contains(binding.Id))
            throw new ArgumentException($"Duplicate series ID '{binding.Id}'.", nameof(binding));
        if (!_aliases.TryAdd(binding.Name, binding))
            throw new ArgumentException($"Duplicate formula alias '{binding.Name}'.", nameof(binding));
        _ids.Add(binding.Id);
    }
}
