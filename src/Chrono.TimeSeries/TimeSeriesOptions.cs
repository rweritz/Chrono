namespace Chrono.TimeSeries;

/// <summary>Storage preference for regular UTC grids. All profiles preserve gaps.</summary>
public enum TimeSeriesProfile
{
    /// <summary>Keep a contiguous window for frequent reads, edits and arithmetic.</summary>
    Performance,
    /// <summary>Compress completed blocks during ordered loads. Keep random edits mutable.</summary>
    Balanced,
    /// <summary>Compact edited blocks eagerly and combine uniform pages.</summary>
    MemoryEfficient
}

/// <summary>Capacity is a hint in slots on a regular grid or points on an irregular series.</summary>
public sealed record TimeSeriesOptions
{
    /// <summary>The storage preference on a regular grid. Defaults to Performance.</summary>
    public TimeSeriesProfile Profile { get; init; } = TimeSeriesProfile.Performance;
    /// <summary>Input alignment for point and segment operations. Defaults to Strict.</summary>
    public AlignMode AlignMode { get; init; } = AlignMode.Strict;
    /// <summary>An optional, nonnegative hint for the initial storage allocation.</summary>
    public int Capacity { get; init; }
}

/// <summary>A maximal sequence of adjacent, equal observations. EndExclusive is null
/// only when the next grid boundary exceeds the representable date range.</summary>
public readonly record struct TimeSeriesRun<T>(DateTimeOffset StartInclusive, DateTimeOffset? EndExclusive, T Value);

/// <summary>
/// A snapshot of the allocated storage. BufferBytes counts the payload of value,
/// bitmask and block arrays, excluding headers, directory and sorted page keys.
/// The performance profile reports its entire reserved capacity in units of 64 slots.
/// Irregular series report their timestamp and value arrays with zero blocks.
/// </summary>
public readonly record struct TimeSeriesStatistics(
    int AllocatedBlocks,
    int ConstantBlocks,
    int SparseBlocks,
    int RunLengthBlocks,
    int DictionaryBlocks,
    int DenseBlocks,
    long BufferBytes)
{
    /// <summary>Reserved adaptive blocks with no observations.</summary>
    public int EmptyBlocks => AllocatedBlocks - ConstantBlocks - SparseBlocks - RunLengthBlocks - DictionaryBlocks - DenseBlocks;
}
