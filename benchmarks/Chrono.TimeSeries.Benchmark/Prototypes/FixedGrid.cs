namespace Chrono.TimeSeries.Prototypes;

// An experiment in grid compatibility, independent of the public Period enum.
internal sealed class FixedGrid
{
    private readonly long _ticks;
    private readonly long _origin;

    public FixedGrid(TimeSpan duration, DateTimeOffset? origin = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(duration, TimeSpan.Zero);
        _ticks = duration.Ticks;
        _origin = (origin ?? DateTimeOffset.UnixEpoch).UtcTicks;
    }

    public static FixedGrid FromPeriod(Period period) =>
        PeriodGeometry.TryGetFixedTicks(period, out var ticks)
            ? new(TimeSpan.FromTicks(ticks), PeriodGeometry.FromSlot(0, period))
            : throw new NotSupportedException();

    public bool EquivalentTo(FixedGrid other) =>
        _ticks == other._ticks && (_origin - other._origin) % _ticks == 0;

    public bool TryGroup(FixedGrid target, out int factor, out long origin)
    {
        var offset = target._origin - _origin;
        if (target._ticks % _ticks != 0 || offset % _ticks != 0 || target._ticks / _ticks > int.MaxValue)
        {
            factor = 0;
            origin = 0;
            return false;
        }

        factor = (int)(target._ticks / _ticks);
        origin = offset / _ticks;
        return true;
    }

    public long Slot(DateTimeOffset timestamp, AlignMode mode = AlignMode.Strict)
    {
        var (slot, remainder) = PeriodGeometry.DivideWithPositiveRemainder(timestamp.UtcTicks - _origin, _ticks);
        if (mode == AlignMode.Strict && remainder != 0)
            throw new ArgumentException("Timestamp is off the fixed grid.", nameof(timestamp));
        return slot;
    }

    public DateTimeOffset At(long slot) => PeriodGeometry.FromFixedSlot(slot, _origin, _ticks);
    public DateTimeOffset Step(DateTimeOffset timestamp, long count) => At(checked(Slot(timestamp) + count));
    public DateTimeOffset Floor(DateTimeOffset timestamp) => At(Slot(timestamp, AlignMode.Truncate));
}

internal sealed class FixedSlots(FixedGrid grid, int capacity = 0)
{
    private readonly SlotWindow<double> _window = new(capacity);

    public void Set(DateTimeOffset timestamp, double value) => _window.Set(grid.Slot(timestamp), value);
    public bool TryGetValue(DateTimeOffset timestamp, out double value) => _window.TryGetValue(grid.Slot(timestamp), out value);

    public SlotWindow<double> Sum(FixedGrid target)
    {
        if (grid.TryGroup(target, out var factor, out var origin))
            return _window.Aggregate<double, SumAggregator<double>>(factor, origin, default);

        var result = new SlotWindow<double>();
        foreach (var (slot, value) in _window.GetPoints())
        {
            var bucket = target.Slot(grid.At(slot), AlignMode.Truncate);
            result.TryGetValue(bucket, out var sum);
            result.Set(bucket, sum + value);
        }
        return result;
    }
}
