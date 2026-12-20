using System.Numerics;

namespace Chrono.TimeSeries.Named;

/// <summary>Pairs a descriptor with a read-only view of its data without copying points.</summary>
public sealed record NamedTimeSeries<T> where T : struct, INumber<T>
{
    /// <summary>Requires the descriptor and data to have the same period.</summary>
    public NamedTimeSeries(SeriesDescriptor Descriptor, IReadOnlyTimeSeries<T> Data)
    {
        ArgumentNullException.ThrowIfNull(Descriptor);
        ArgumentNullException.ThrowIfNull(Data);
        if (Descriptor.Period != Data.Period)
            throw new ArgumentException("The data period must match the descriptor period.", nameof(Data));

        this.Descriptor = Descriptor;
        this.Data = Data;
    }

    /// <summary>Identity and metadata of this series.</summary>
    public SeriesDescriptor Descriptor { get; }

    /// <summary>The original series viewed through its read-only interface.</summary>
    public IReadOnlyTimeSeries<T> Data { get; }
}
