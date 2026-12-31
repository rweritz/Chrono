using System.Numerics;
using System.Runtime.CompilerServices;

namespace Aion;

/// <summary>
/// Absolute, signed slot numbers keep block boundaries stable when earlier data arrives.
/// Each page covers 1,024 slots. Pages exist only where observations exist.
/// </summary>
internal sealed partial class AdaptiveWindow<T> where T : struct, INumber<T>
{
    private const int PageShift = 4;
    private const int BlocksPerPage = 1 << PageShift;
    private const int SlotsPerPage = BlocksPerPage << 6;
    private const int BlockMask = BlocksPerPage - 1;
    private readonly Dictionary<long, AdaptiveBlock<T>[]> _pages;
    private long[]? _orderedKeys;
    private long _highBlock = long.MinValue;

    private bool _eager;

    public AdaptiveWindow(int capacity = 0, bool eager = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(capacity);
        _eager = eager;
        _pages = new(capacity == 0 ? 0 : 1 + ((capacity - 1) >> (6 + PageShift)));
    }

    public int Count { get; private set; }

    public AdaptiveWindow<T> Copy()
    {
        var copy = new AdaptiveWindow<T>(eager: _eager) { Count = Count, _highBlock = _highBlock };
        copy._pages.EnsureCapacity(_pages.Count);
        foreach (var (key, page) in _pages)
        {
            var blocks = new AdaptiveBlock<T>[page.Length];
            for (int i = 0; i < page.Length; i++)
                blocks[i] = page[i].Copy();
            copy._pages.Add(key, blocks);
        }
        return copy;
    }

    private long[] OrderedKeys
    {
        get
        {
            if (_orderedKeys is not null)
                return _orderedKeys;

            var keys = _pages.Keys.ToArray();
            Array.Sort(keys);
            return _orderedKeys = keys;
        }
    }

    internal ulong ReadMask(long blockStart)
    {
        var number = blockStart >> 6;
        return _pages.TryGetValue(number >> PageShift, out var page)
            ? page[page.Length == 1 ? 0 : number & BlockMask].Present
            : 0;
    }

    public bool TryGetValue(long slot, out T value)
    {
        var number = slot >> 6;
        if (_pages.TryGetValue(number >> PageShift, out var page))
        {
            ref var block = ref page[page.Length == 1 ? 0 : number & BlockMask];
            var index = (int)(slot & 63);
            if ((block.Present & (1UL << index)) != 0)
            {
                value = block.Read(index);
                return true;
            }
        }

        value = T.Zero;
        return false;
    }

    public void Set(long slot, T value)
    {
        ref var block = ref WritableBlock(slot >> 6);
        var index = (int)(slot & 63);
        var isNew = (block.Present & (1UL << index)) == 0;
        // Leave the active append block writable until it fills. Repacking each
        // new observation would repeatedly decode and reallocate the same block.
        var appending = _eager && (slot >> 6) == _highBlock && (block.Present >> index) == 0;
        block.Set(index, value);
        if (_eager && (!appending || index == 63))
            CompactEdit(slot >> 6, ref block);
        if (isNew)
            Count++;
    }

    public void SetSegment(long start, long endExclusive, T value)
    {
        if (endExclusive <= start)
            throw new ArgumentOutOfRangeException(nameof(endExclusive), "Segment write end must be after the segment write start.");

        while (start < endExclusive)
        {
            var number = start >> 6;
            if (_eager && AdaptiveBlock<T>.CanCoalesce &&
                (start & (SlotsPerPage - 1)) == 0 && endExclusive - start >= SlotsPerPage)
            {
                AdvanceHighBlock(number + BlockMask);
                var key = number >> PageShift;
                if (_pages.TryGetValue(key, out var existing))
                    Count -= PageCount(existing);
                else
                    _orderedKeys = null;

                var blockValue = new AdaptiveBlock<T>();
                blockValue.Fill(ulong.MaxValue, value);
                _pages[key] = [blockValue];
                Count += SlotsPerPage;
                start += SlotsPerPage;
                continue;
            }

            var next = Math.Min(endExclusive, (number + 1) << 6);
            var mask = (ulong.MaxValue << (int)(start & 63)) & (ulong.MaxValue >> (int)(-next & 63));
            ref var block = ref WritableBlock(number);
            var added = BitOperations.PopCount(mask & ~block.Present);
            block.Fill(mask, value);
            Count += added;
            if (_eager)
                CompactEdit(number, ref block);
            start = next;
        }
    }

    // A one-element page represents 16 identical, full constant blocks.
    // These have no mutable buffers, so expanding the page only copies values.
    private AdaptiveBlock<T>[] ExpandPage(long key, AdaptiveBlock<T>[] page)
    {
        if (page.Length != 1)
            return page;
        var expanded = new AdaptiveBlock<T>[BlocksPerPage];
        Array.Fill(expanded, page[0]);
        return _pages[key] = expanded;
    }

    private void CompactEdit(long number, ref AdaptiveBlock<T> block)
    {
        block.Optimize();
        if (block.Present == ulong.MaxValue && block.Encoding == BlockEncoding.Constant)
            CompactPage(number >> PageShift);
    }

    private void CompactPage(long key)
    {
        var page = _pages[key];
        if (page.Length == 1)
            return;
        foreach (ref var block in page.AsSpan())
            if (block.Present != ulong.MaxValue || block.Encoding != BlockEncoding.Constant ||
                !AdaptiveBlock<T>.SameValue(block.Constant, page[0].Constant))
                return;
        _pages[key] = [page[0]];
    }

    private static int PageCount(AdaptiveBlock<T>[] page)
    {
        if (page.Length == 1)
            return SlotsPerPage;
        var count = 0;
        foreach (ref var block in page.AsSpan())
            count += BitOperations.PopCount(block.Present);
        return count;
    }

    private void AdvanceHighBlock(long number, bool compactPrevious = true)
    {
        if (number <= _highBlock)
            return;
        if (compactPrevious && _highBlock != long.MinValue &&
            _pages.TryGetValue(_highBlock >> PageShift, out var previous) && previous.Length != 1)
            previous[_highBlock & BlockMask].Optimize();
        _highBlock = number;
    }

    private ref AdaptiveBlock<T> WritableBlock(long number, bool compactPrevious = true)
    {
        AdvanceHighBlock(number, compactPrevious);

        var key = number >> PageShift;
        if (!_pages.TryGetValue(key, out var page))
        {
            page = new AdaptiveBlock<T>[BlocksPerPage];
            _pages.Add(key, page);
            _orderedKeys = null;
        }
        return ref ExpandPage(key, page)[number & BlockMask];
    }

    public bool Remove(long slot)
    {
        var number = slot >> 6;
        var key = number >> PageShift;
        if (!_pages.TryGetValue(key, out var page))
            return false;

        page = ExpandPage(key, page);
        ref var block = ref page[number & BlockMask];
        var index = (int)(slot & 63);
        if ((block.Present & (1UL << index)) == 0)
            return false;

        block.Remove(1UL << index);
        if (_eager)
            block.Optimize();
        Count--;
        if (block.Present == 0)
        {
            if (_highBlock == number)
                _highBlock = long.MinValue;

            foreach (ref var candidate in page.AsSpan())
                if (candidate.Present != 0)
                    return true;

            _pages.Remove(key);
            _orderedKeys = null;
        }
        return true;
    }

    public void RemoveSegment(long start, long endExclusive)
    {
        // Snapshot populated page keys so even a range across centuries skips gaps.
        var keys = OrderedKeys;
        int first = Array.BinarySearch(keys, start >> (PageShift + 6));
        for (int i = first < 0 ? ~first : first; i < keys.Length; i++)
        {
            long key = keys[i];
            long pageStart = key << (PageShift + 6);
            if (pageStart >= endExclusive)
                break;

            var page = _pages[key];
            if (start <= pageStart && endExclusive >= pageStart + SlotsPerPage)
            {
                Count -= PageCount(page);
            }
            else
            {
                page = ExpandPage(key, page);
                bool empty = true;
                for (int j = 0; j < page.Length; j++)
                {
                    ref var block = ref page[j];
                    long origin = pageStart + (j << 6);
                    if (block.Present != 0 && start < origin + 64 && endExclusive > origin)
                    {
                        var mask = (ulong.MaxValue << (int)Math.Max(0, start - origin)) &
                                   (ulong.MaxValue >> (int)Math.Max(0, origin + 64 - endExclusive));
                        Count -= BitOperations.PopCount(block.Present & mask);
                        block.Remove(mask);
                        if (block.Present == 0 && _highBlock == origin >> 6)
                            _highBlock = long.MinValue;
                        if (_eager)
                            block.Optimize();
                    }
                    empty &= block.Present == 0;
                }
                if (!empty)
                    continue;
            }

            _pages.Remove(key);
            _orderedKeys = null;
            if (_highBlock >> PageShift == key)
                _highBlock = long.MinValue;
        }
    }

    public void Clear()
    {
        _pages.Clear();
        _orderedKeys = null;
        _highBlock = long.MinValue;
        Count = 0;
    }

    public void EnableEagerCompaction()
    {
        _eager = true;
        Optimize();
    }

    public void Optimize()
    {
        if (_eager)
            _pages.TrimExcess();

        foreach (var key in OrderedKeys)
        {
            foreach (ref var block in _pages[key].AsSpan())
                block.Optimize();
            if (_eager)
                CompactPage(key);
        }
    }

    public TimeSeriesStatistics GetStatistics()
    {
        int constants = 0, sparse = 0, runs = 0, dictionaries = 0, dense = 0;
        int allocated = 0;
        long bytes = 0;
        foreach (var page in _pages.Values)
        {
            allocated += page.Length;
            bytes += (long)page.Length * Unsafe.SizeOf<AdaptiveBlock<T>>();
            foreach (ref var block in page.AsSpan())
            {
                bytes += block.BufferBytes;
                switch (block.Encoding)
                {
                    case BlockEncoding.Constant: constants++; break;
                    case BlockEncoding.Sparse: sparse++; break;
                    case BlockEncoding.RunLength: runs++; break;
                    case BlockEncoding.Dictionary: dictionaries++; break;
                    case BlockEncoding.Dense: dense++; break;
                }
            }
        }
        return new(allocated, constants, sparse, runs, dictionaries, dense, bytes);
    }

    public long Boundary(bool first)
    {
        if (Count == 0)
            throw new InvalidOperationException("Series is empty.");

        var keys = OrderedKeys;
        var key = first ? keys[0] : keys[^1];
        var page = _pages[key];
        for (int i = 0; i < BlocksPerPage; i++)
        {
            var index = first ? i : BlockMask - i;
            var mask = page[page.Length == 1 ? 0 : index].Present;
            if (mask != 0)
            {
                var offset = first ? BitOperations.TrailingZeroCount(mask) : BitOperations.Log2(mask);
                return (((key << PageShift) + index) << 6) + offset;
            }
        }
        throw new InvalidOperationException("Empty page in adaptive storage.");
    }

    public IEnumerable<(long Number, AdaptiveBlock<T> Block)> GetBlocks()
    {
        foreach (var key in OrderedKeys)
        {
            var page = _pages[key];
            for (int i = 0; i < BlocksPerPage; i++)
            {
                var block = page[page.Length == 1 ? 0 : i];
                if (block.Present != 0)
                    yield return ((key << PageShift) + i, block);
            }
        }
    }

    public IEnumerable<(long Slot, T Value)> GetPoints()
    {
        foreach (var (number, block) in GetBlocks())
        {
            for (var mask = block.Present; mask != 0; mask &= mask - 1)
            {
                var index = BitOperations.TrailingZeroCount(mask);
                yield return ((number << 6) + index, block.Read(index));
            }
        }
    }
}
