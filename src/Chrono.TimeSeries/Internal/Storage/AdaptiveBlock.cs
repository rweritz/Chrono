using System.Numerics;
using System.Runtime.CompilerServices;

namespace Chrono.TimeSeries;

internal enum BlockEncoding : byte
{
    Empty,
    Constant,
    Sparse,
    RunLength,
    Dictionary,
    Dense
}

// Each block owns its buffer. Mutate blocks by reference and never share a mutable
// buffer between series. Only Present determines whether a slot has a value.
internal struct AdaptiveBlock<T> where T : struct, INumber<T>
{
    // Marks run starts, or selects the second dictionary entry. Run starts are
    // computed across present points, so a gap needn't duplicate a repeated value.
    private ulong _codes;

    // More than two dictionary values use two 4-bit selectors per byte.
    // Once built these selectors are immutable, including across scalar results.
    private byte[]? _selectors;
    private bool _repack;

    internal long BufferBytes => (Values?.LongLength ?? 0) * Unsafe.SizeOf<T>() + (_selectors?.Length ?? 0);

    internal ulong Present { get; private set; }
    internal BlockEncoding Encoding { get; private set; }
    internal T Constant { get; private set; }
    internal T[]? Values { get; private set; }

    internal readonly AdaptiveBlock<T> Copy()
    {
        var copy = this;
        // Selectors are immutable. Each block owns its mutable value buffer.
        if (Values is not null)
            copy.Values = (T[])Values.Clone();
        return copy;
    }

    // Numeric equality can discard signed zeros, NaN payloads and decimal scales.
    // Unknown numeric structs may have padding, references or custom operators.
    internal static bool CanCoalesce => typeof(T).IsPrimitive || typeof(T) == typeof(Half) ||
        typeof(T) == typeof(decimal) || typeof(T) == typeof(Int128) || typeof(T) == typeof(UInt128);

    internal static bool SameValue(T a, T b) =>
        CanCoalesce ? Same(a, b) : EqualityComparer<T>.Default.Equals(a, b);

    private static bool Same(T a, T b) => Unsafe.SizeOf<T>() switch
    {
        1 => Unsafe.BitCast<T, byte>(a) == Unsafe.BitCast<T, byte>(b),
        2 => Unsafe.BitCast<T, ushort>(a) == Unsafe.BitCast<T, ushort>(b),
        4 => Unsafe.BitCast<T, uint>(a) == Unsafe.BitCast<T, uint>(b),
        8 => Unsafe.BitCast<T, ulong>(a) == Unsafe.BitCast<T, ulong>(b),
        16 => Unsafe.BitCast<T, UInt128>(a) == Unsafe.BitCast<T, UInt128>(b),
        _ => false
    };

    // Takes ownership of a fresh 64-element output buffer.
    internal static AdaptiveBlock<T> FromDense(ulong present, T[] values) =>
        present == 0 ? default : new() { Present = present, Values = values, Encoding = BlockEncoding.Dense };

    // Caller has already tested Present. The inclusive prefix also works at bit 63.
    internal readonly T Read(int index)
    {
        if (Encoding == BlockEncoding.Constant)
            return Constant;

        var offset = Encoding switch
        {
            BlockEncoding.Dense => index,
            BlockEncoding.Dictionary => _selectors is null ? (int)((_codes >> index) & 1)
                : (_selectors[index >> 1] >> ((index & 1) * 4)) & 15,
            BlockEncoding.Sparse => BitOperations.PopCount(Present & ((1UL << index) - 1)),
            _ => BitOperations.PopCount(_codes & (ulong.MaxValue >> (63 - index))) - 1
        };
        return Values![offset];
    }

    // Stop at the first missing slot or the next encoded run boundary.
    // Other encodings require comparing adjacent values in the caller.
    internal readonly int RunLengthAt(int index)
    {
        if (Encoding is not (BlockEncoding.Constant or BlockEncoding.RunLength))
            return 1;
        var gaps = ~(Present >> index);
        var nextChange = (_codes >> index) & ~1UL;
        return BitOperations.TrailingZeroCount(gaps | nextChange);
    }

    internal void Set(int index, T value)
    {
        if (Encoding == BlockEncoding.Dense)
        {
            Values![index] = value;
            Present |= 1UL << index;
            return;
        }
        Fill(1UL << index, value);
    }

    internal void Fill(ulong mask, T value)
    {
        if (mask == 0)
            return;

        if (CanCoalesce && ((Present & ~mask) == 0 ||
            (Encoding == BlockEncoding.Constant && Same(Constant, value))))
        {
            this = new() { Present = Present | mask, Constant = value, Encoding = BlockEncoding.Constant };
            return;
        }

        Expand();
        Present |= mask;
        while (mask != 0)
        {
            Values![BitOperations.TrailingZeroCount(mask)] = value;
            mask &= mask - 1;
        }
    }

    internal void Remove(ulong mask)
    {
        var remaining = Present & ~mask;
        if (remaining == 0)
        {
            this = default;
            return;
        }
        if (remaining == Present)
            return;

        if (Encoding != BlockEncoding.Constant)
        {
            Expand();
            for (var bits = mask & Present; bits != 0; bits &= bits - 1)
                Values![BitOperations.TrailingZeroCount(bits)] = default;
        }
        Present = remaining;
    }

    private void Expand()
    {
        if (Encoding == BlockEncoding.Dense)
            return;

        var buffer = new T[64];
        if (Encoding == BlockEncoding.Constant && Present == ulong.MaxValue)
            Array.Fill(buffer, Constant);
        else
            for (var bits = Present; bits != 0; bits &= bits - 1)
            {
                var index = BitOperations.TrailingZeroCount(bits);
                buffer[index] = Read(index);
            }
        this = new() { Present = Present, Values = buffer, Encoding = BlockEncoding.Dense };
    }

    // A block stays writable until compaction. Scan at most 64 values, allocating
    // only the selected encoding. Sparse and run-length share the same rank lookup.
    internal void Optimize()
    {
        // Arithmetic can make formerly distinct packed entries equal. Recheck
        // those outputs on explicit optimization, leaving clean blocks intact.
        if (_repack)
        {
            _repack = false;
            // Small packed outputs with distinct entries cannot shrink. Avoid
            // allocating a dense buffer just to recover the same short runs.
            if (Values!.Length <= 8 && AllDistinct(Values))
                return;
            Expand();
        }
        if (Encoding != BlockEncoding.Dense)
            return;

        var dense = Values!;
        var changes = Present;
        if (CanCoalesce)
        {
            var first = dense[BitOperations.TrailingZeroCount(Present)];
            var previous = first;
            T second = default;
            ulong selectors = 0;
            var twoValues = true;
            for (var bits = Present & (Present - 1); bits != 0; bits &= bits - 1)
            {
                var index = BitOperations.TrailingZeroCount(bits);
                var value = dense[index];
                if (Same(previous, value))
                    changes &= ~(1UL << index);
                previous = value;

                if (twoValues && !Same(first, value))
                {
                    if (selectors == 0)
                        second = value;
                    else if (!Same(second, value))
                        twoValues = false;
                    selectors |= 1UL << index;
                }
            }

            if (selectors == 0)
            {
                this = new() { Present = Present, Constant = first, Encoding = BlockEncoding.Constant };
                return;
            }
            var runs = BitOperations.PopCount(changes);
            if (twoValues && runs > 2)
            {
                Encoding = BlockEncoding.Dictionary;
                _codes = selectors;
                Values = [first, second];
                return;
            }
            if (!twoValues && (runs - 3) * Unsafe.SizeOf<T>() > 32 && TryPackDictionary(runs))
                return;
        }

        if (changes == ulong.MaxValue)
            return;

        var packed = new T[BitOperations.PopCount(changes)];
        var next = 0;
        for (var bits = changes; bits != 0; bits &= bits - 1)
            packed[next++] = dense[BitOperations.TrailingZeroCount(bits)];
        Values = packed;
        _codes = changes;
        Encoding = changes == Present ? BlockEncoding.Sparse : BlockEncoding.RunLength;
    }

    private static bool AllDistinct(T[] values)
    {
        for (int i = 1; i < values.Length; i++)
            for (int j = 0; j < i; j++)
                if (Same(values[i], values[j]))
                    return false;
        return true;
    }

    // Bound the search even for high-cardinality inputs. Only pay for the
    // extra selector array when it beats the alternative packed run payload.
    private bool TryPackDictionary(int runs)
    {
        Span<byte> entries = stackalloc byte[8];
        Span<byte> selectors = stackalloc byte[32];
        selectors.Clear();
        var dense = Values!;
        int count = 0;
        for (var bits = Present; bits != 0; bits &= bits - 1)
        {
            var index = BitOperations.TrailingZeroCount(bits);
            int k = 0;
            while (k < count && !Same(dense[entries[k]], dense[index]))
                k++;
            if (k == count)
            {
                if (count == entries.Length || (runs - count - 1) * Unsafe.SizeOf<T>() <= selectors.Length)
                    return false;
                entries[count++] = (byte)index;
            }
            selectors[index >> 1] |= (byte)(k << ((index & 1) * 4));
        }

        var palette = new T[count];
        for (int i = 0; i < count; i++)
            palette[i] = dense[entries[i]];
        Values = palette;
        _selectors = selectors.ToArray();
        Encoding = BlockEncoding.Dictionary;
        return true;
    }

    // Equal masks allow arithmetic on the compressed buffers themselves.
    // Merging run boundaries preserves gaps and avoids expanding either series.
    internal readonly bool TryCombinePacked<TOp>(AdaptiveBlock<T> other, TOp op, out AdaptiveBlock<T> result)
        where TOp : struct, INumericOperator<T>
    {
        result = default;
        if (Present != other.Present)
            return false;

        if (Encoding == other.Encoding && (Encoding == BlockEncoding.Sparse ||
            (Encoding == BlockEncoding.Dictionary && _codes == other._codes &&
                _selectors.AsSpan().SequenceEqual(other._selectors))))
        {
            result = this;
            var output = new T[Values!.Length];
            NumericSpanOperations<T>.Combine(Values, other.Values, output, op);
            result.Values = output;
            result._repack = CanCoalesce;
            return true;
        }

        if (Encoding is not (BlockEncoding.Constant or BlockEncoding.RunLength) ||
            other.Encoding is not (BlockEncoding.Constant or BlockEncoding.RunLength))
            return false;

        var changes = _codes | other._codes;
        if (changes == 0)
        {
            result.Fill(Present, op.Apply(Constant, other.Constant));
            return true;
        }

        var packed = new T[BitOperations.PopCount(changes)];
        int k = 0;
        for (var bits = changes; bits != 0; bits &= bits - 1)
        {
            int index = BitOperations.TrailingZeroCount(bits);
            packed[k++] = op.Apply(Read(index), other.Read(index));
        }

        result = new() { Present = Present, Encoding = BlockEncoding.RunLength, Values = packed, _codes = changes, _repack = true };
        return true;
    }

    internal readonly AdaptiveBlock<T> Transform<TOp>(T scalar, TOp op)
        where TOp : struct, INumericOperator<T>
    {
        var result = this;
        if (Encoding == BlockEncoding.Empty)
            return result;
        if (Encoding == BlockEncoding.Constant)
        {
            result.Constant = op.Apply(Constant, scalar);
            return result;
        }

        var input = Values!;
        var output = new T[input.Length];
        // A packed buffer has no unused entries. Dense gaps must never participate
        // in numeric operations, particularly division and custom operators.
        if (Encoding != BlockEncoding.Dense || Present == ulong.MaxValue)
            NumericSpanOperations<T>.Transform(input, scalar, output, op);
        else
        {
            for (var bits = Present; bits != 0; bits &= bits - 1)
            {
                var index = BitOperations.TrailingZeroCount(bits);
                output[index] = op.Apply(input[index], scalar);
            }
        }
        result.Values = output;
        result._repack = CanCoalesce && Encoding != BlockEncoding.Dense;
        return result;
    }
}
