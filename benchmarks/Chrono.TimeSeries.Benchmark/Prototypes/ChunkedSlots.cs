namespace Chrono.TimeSeries.Prototypes;

// Only the operations measured by the experiment. Keep absolute slots inside
// each chunk so the existing window handles bitsets and vectorized arithmetic.
internal sealed class ChunkedSlots
{
    private readonly SortedList<long, SlotWindow<double>> _chunks = new();
    private readonly PeriodGeometry.SlotGrid _grid = new(Period.FiveMinutes, AlignMode.Strict);
    private readonly int _size;

    public ChunkedSlots(int size)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size);
        _size = size;
    }

    public int ChunkCount => _chunks.Count;

    private long Key(long slot) => PeriodGeometry.DivideWithPositiveRemainder(slot, _size).Quotient;

    public void Set(DateTimeOffset timestamp, double value)
    {
        var slot = _grid.ToSlot(timestamp);
        var key = Key(slot);
        if (!_chunks.TryGetValue(key, out var chunk))
            _chunks.Add(key, chunk = new SlotWindow<double>(_size));
        chunk.Set(slot, value);
    }

    public bool TryGetValue(DateTimeOffset timestamp, out double value)
    {
        var slot = _grid.ToSlot(timestamp);
        value = 0;
        return _chunks.TryGetValue(Key(slot), out var chunk) && chunk.TryGetValue(slot, out value);
    }

    public bool Remove(DateTimeOffset timestamp)
    {
        var slot = _grid.ToSlot(timestamp);
        var key = Key(slot);
        if (!_chunks.TryGetValue(key, out var chunk) || !chunk.Remove(slot))
            return false;
        if (chunk.Count == 0)
            _chunks.Remove(key);
        return true;
    }

    public IEnumerable<TimeSeriesPoint<double>> GetPoints()
    {
        foreach (var chunk in _chunks.Values)
            foreach (var (slot, value) in chunk.GetPoints())
                yield return new(PeriodGeometry.FromSlot(slot, Period.FiveMinutes), value);
    }

    public ChunkedSlots AddIntersection(ChunkedSlots other)
    {
        if (_size != other._size)
            throw new ArgumentException("Chunk sizes must match.", nameof(other));

        var result = new ChunkedSlots(_size);
        foreach (var (key, left) in _chunks)
        {
            if (!other._chunks.TryGetValue(key, out var right))
                continue;
            var sum = left.Combine(right, MissingValuePolicy.Intersection, new AddOperator<double>());
            if (sum.Count > 0)
                result._chunks.Add(key, sum);
        }
        return result;
    }
}
