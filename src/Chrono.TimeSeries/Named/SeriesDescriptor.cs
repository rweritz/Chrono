namespace Chrono;

/// <summary>Stable identity and metadata for a series, independent of its storage.</summary>
public sealed record SeriesDescriptor
{
    /// <summary>Creates a descriptor with a nonempty ID and a stable, case-sensitive name.</summary>
    public SeriesDescriptor(Guid Id, string Name, string DisplayName, string Unit, Granularity Granularity)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(Id, Guid.Empty);
        ArgumentException.ThrowIfNullOrWhiteSpace(Name);
        ArgumentException.ThrowIfNullOrWhiteSpace(DisplayName);
        ArgumentNullException.ThrowIfNull(Unit);
        if (!Enum.IsDefined(Granularity))
            throw new ArgumentOutOfRangeException(nameof(Granularity));

        this.Id = Id;
        this.Name = Name;
        this.DisplayName = DisplayName;
        this.Unit = Unit;
        this.Granularity = Granularity;
    }

    /// <summary>Persistent series identifier.</summary>
    public Guid Id { get; }

    /// <summary>Identifier used for ordinal lookups.</summary>
    public string Name { get; }

    /// <summary>Human-readable label. Multiple series may share a label.</summary>
    public string DisplayName { get; }

    /// <summary>Unit label, which may be empty.</summary>
    public string Unit { get; }

    /// <summary>Granularity of the underlying data.</summary>
    public Granularity Granularity { get; }

    /// <summary>UTC for standard periods and Unrestricted for NonStandard.</summary>
    public string Alignment => Granularity == Granularity.NonStandard ? "Unrestricted" : "UTC";
}
