namespace Chrono.TimeSeries.Named;

/// <summary>Stable identity and metadata for a series, independent of its storage.</summary>
public sealed record SeriesDescriptor
{
    /// <summary>Creates a descriptor with a nonempty ID and a stable, lowercase ASCII name.</summary>
    public SeriesDescriptor(Guid Id, string Name, string DisplayName, string Unit, Granularity Period)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(Id, Guid.Empty);
        ArgumentException.ThrowIfNullOrEmpty(Name);
        if (!IsValidName(Name))
            throw new ArgumentException("Expected a series name matching [a-z][a-z0-9_]*.", nameof(Name));
        ArgumentException.ThrowIfNullOrWhiteSpace(DisplayName);
        ArgumentNullException.ThrowIfNull(Unit);
        if (!Enum.IsDefined(Period))
            throw new ArgumentOutOfRangeException(nameof(Period));

        this.Id = Id;
        this.Name = Name;
        this.DisplayName = DisplayName;
        this.Unit = Unit;
        this.Period = Period;
    }

    /// <summary>Checks for a lowercase ASCII letter followed by lowercase ASCII letters, digits or underscores.</summary>
    public static bool IsValidName(string? name) =>
        !string.IsNullOrEmpty(name) && char.IsAsciiLetterLower(name[0]) &&
        name.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '_');

    /// <summary>Persistent series identifier.</summary>
    public Guid Id { get; }

    /// <summary>Identifier used for ordinal lookups.</summary>
    public string Name { get; }

    /// <summary>Human-readable label. Multiple series may share a label.</summary>
    public string DisplayName { get; }

    /// <summary>Unit label, which may be empty.</summary>
    public string Unit { get; }

    /// <summary>Period of the underlying data.</summary>
    public Granularity Period { get; }

    /// <summary>UTC for standard periods and Unrestricted for NonStandard.</summary>
    public string Alignment => Period == Granularity.NonStandard ? "Unrestricted" : "UTC";
}
