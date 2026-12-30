using System.Numerics;

namespace Aion;

/// <summary>Pairs a descriptor with a read-only view of its data without copying points.</summary>
public sealed record NamedTimeSeries<T> where T : struct, INumber<T>
{
    /// <summary>Requires the descriptor and data to have the same granularity.</summary>
    public NamedTimeSeries(SeriesDescriptor Descriptor, IReadOnlyTimeSeries<T> Data)
    {
        ArgumentNullException.ThrowIfNull(Descriptor);
        ArgumentNullException.ThrowIfNull(Data);
        if (Descriptor.Granularity != Data.Granularity)
            throw new ArgumentException("The data granularity must match the descriptor granularity.", nameof(Data));

        this.Descriptor = Descriptor;
        this.Data = Data;
    }

    /// <summary>Identity and metadata of this series.</summary>
    public SeriesDescriptor Descriptor { get; }

    /// <summary>The original series viewed through its read-only interface.</summary>
    public IReadOnlyTimeSeries<T> Data { get; }
}
