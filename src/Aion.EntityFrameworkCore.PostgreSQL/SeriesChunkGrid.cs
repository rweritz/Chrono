namespace Aion.EntityFrameworkCore.PostgreSQL;

internal readonly struct SeriesChunkGrid
{
    private readonly PeriodGeometry.SlotGrid _grid;
    private readonly int _size;
    private readonly long _firstSlot;

    public SeriesChunkGrid(SeriesHeader header)
    {
        _grid = new(header.Granularity);
        _size = header.ChunkSize;
        _firstSlot = _grid.FloorSlot(DateTimeOffset.MinValue);
    }

    public (DateTime Start, int Index) Locate(DateTimeOffset timestamp)
    {
        var slot = _grid.ToSlot(timestamp);
        var start = ChunkStart(slot);
        return (new(_grid.UtcTicksFromSlot(start), DateTimeKind.Utc), (int)(slot - start));
    }

    public DateTime FirstCandidate(DateTimeOffset from) =>
        new(_grid.UtcTicksFromSlot(ChunkStart(_grid.FloorSlot(from))), DateTimeKind.Utc);

    public long SlotOf(DateTime start) => _grid.ToSlot(start.Ticks);

    public long UtcTicksAt(long slot) => _grid.UtcTicksFromSlot(slot);

    private long ChunkStart(long slot)
    {
        var remainder = slot % _size;
        if (remainder < 0)
            remainder += _size;
        // The first window can start before year 1; keep only representable slots.
        return Math.Max(_firstSlot, slot - remainder);
    }
}
