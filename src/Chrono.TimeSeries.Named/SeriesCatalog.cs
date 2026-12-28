using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace Chrono.TimeSeries.Named;

/// <summary>Resolves metadata without requiring access to point data.</summary>
public interface ISeriesCatalog
{
    /// <summary>Finds a series by ID or throws <see cref="KeyNotFoundException"/>.</summary>
    SeriesDescriptor Get(Guid id);

    /// <summary>Finds a series by exact name or throws <see cref="KeyNotFoundException"/>.</summary>
    SeriesDescriptor Get(string name);

    /// <summary>Looks up an exact name. Returns false and sets series to null if absent.</summary>
    bool TryGet(string name, [MaybeNullWhen(false)] out SeriesDescriptor series);

    /// <summary>Enumerates all descriptors.</summary>
    IEnumerable<SeriesDescriptor> GetAll();
}

/// <summary>Metadata catalog with unique IDs and ordinal, case-sensitive names.</summary>
public class SeriesCatalog : ISeriesCatalog
{
    private readonly Dictionary<Guid, SeriesDescriptor> _byId = new();
    private readonly Dictionary<string, SeriesDescriptor> _byName = new(StringComparer.Ordinal);

    /// <summary>Indexes the given descriptors. Duplicate IDs or names are rejected.</summary>
    public SeriesCatalog(IEnumerable<SeriesDescriptor> series)
    {
        ArgumentNullException.ThrowIfNull(series);
        foreach (var descriptor in series)
            Register(descriptor);
    }

    private protected void Register(SeriesDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        if (_byId.ContainsKey(descriptor.Id))
            throw new ArgumentException($"Duplicate series ID '{descriptor.Id}'.", nameof(descriptor));
        if (!_byName.TryAdd(descriptor.Name, descriptor))
            throw new ArgumentException($"Duplicate series name '{descriptor.Name}'.", nameof(descriptor));
        _byId.Add(descriptor.Id, descriptor);
    }

    /// <inheritdoc/>
    public SeriesDescriptor Get(Guid id) => _byId[id];

    /// <inheritdoc/>
    public SeriesDescriptor Get(string name) => _byName[name];

    /// <inheritdoc/>
    public bool TryGet(string name, [MaybeNullWhen(false)] out SeriesDescriptor series) => _byName.TryGetValue(name, out series);

    /// <inheritdoc/>
    public IEnumerable<SeriesDescriptor> GetAll() => _byId.Values;
}

/// <summary>Looks up observations independently of descriptor resolution.</summary>
public interface ISeriesDataLookup<T> where T : struct, INumber<T>
{
    /// <summary>Gets data by ID or throws <see cref="KeyNotFoundException"/>.</summary>
    IReadOnlyTimeSeries<T> GetData(Guid id);
}

/// <summary>In-memory catalog retaining references to the registered series.</summary>
public sealed class SeriesCatalog<T>() : SeriesCatalog([]), ISeriesDataLookup<T> where T : struct, INumber<T>
{
    private readonly Dictionary<Guid, IReadOnlyTimeSeries<T>> _data = new();

    /// <summary>Registers a series with a new ID and the period of the supplied data.</summary>
    public SeriesDescriptor Add(string name, string displayName, string unit, IReadOnlyTimeSeries<T> data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var descriptor = new SeriesDescriptor(Guid.NewGuid(), name, displayName, unit, data.Period);
        Add(new NamedTimeSeries<T>(descriptor, data));
        return descriptor;
    }

    /// <summary>Registers a series, preserving its existing ID and name.</summary>
    public void Add(NamedTimeSeries<T> series)
    {
        ArgumentNullException.ThrowIfNull(series);
        Register(series.Descriptor);
        _data.Add(series.Descriptor.Id, series.Data);
    }

    /// <summary>Gets data by ID or throws <see cref="KeyNotFoundException"/>.</summary>
    public IReadOnlyTimeSeries<T> GetData(Guid id) => _data[id];
}
