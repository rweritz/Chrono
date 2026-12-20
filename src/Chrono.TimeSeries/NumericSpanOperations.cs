using System.Numerics;
using System.Runtime.InteropServices;

namespace Chrono.TimeSeries;

// Value-type operators let the JIT specialize both the vector loop and its scalar tail.
internal interface INumericOperator<T> where T : struct, INumber<T>
{
    T Apply(T left, T right);
    Vector<T> Apply(Vector<T> left, Vector<T> right);
    bool CanVectorize { get; }
}

internal readonly struct AddOperator<T> : INumericOperator<T> where T : struct, INumber<T>
{
    public T Apply(T left, T right) => left + right;
    public Vector<T> Apply(Vector<T> left, Vector<T> right) => left + right;
    public bool CanVectorize => true;
}

internal readonly struct SubtractOperator<T> : INumericOperator<T> where T : struct, INumber<T>
{
    public T Apply(T left, T right) => left - right;
    public Vector<T> Apply(Vector<T> left, Vector<T> right) => left - right;
    public bool CanVectorize => true;
}

internal readonly struct MultiplyOperator<T> : INumericOperator<T> where T : struct, INumber<T>
{
    public T Apply(T left, T right) => left * right;
    public Vector<T> Apply(Vector<T> left, Vector<T> right) => left * right;
    public bool CanVectorize => true;
}

internal readonly struct DivideOperator<T> : INumericOperator<T> where T : struct, INumber<T>
{
    public T Apply(T left, T right) => left / right;
    public Vector<T> Apply(Vector<T> left, Vector<T> right) => left / right;
    public bool CanVectorize => typeof(T) == typeof(double) || typeof(T) == typeof(float);
}

internal static class NumericSpanOperations<T> where T : struct, INumber<T>
{
    public static void Combine<TOp>(ReadOnlySpan<T> left, ReadOnlySpan<T> right, Span<T> destination, TOp op)
        where TOp : struct, INumericOperator<T>
    {
        var i = 0;
        if (Vector.IsHardwareAccelerated && Vector<T>.IsSupported && op.CanVectorize)
        {
            var a = MemoryMarshal.Cast<T, Vector<T>>(left);
            var b = MemoryMarshal.Cast<T, Vector<T>>(right);
            var output = MemoryMarshal.Cast<T, Vector<T>>(destination);
            for (var j = 0; j < a.Length; j++)
                output[j] = op.Apply(a[j], b[j]);
            i = a.Length * Vector<T>.Count;
        }

        for (; i < left.Length; i++)
            destination[i] = op.Apply(left[i], right[i]);
    }

    public static void Transform<TOp>(ReadOnlySpan<T> input, T scalar, Span<T> destination, TOp op)
        where TOp : struct, INumericOperator<T>
    {
        var i = 0;
        if (Vector.IsHardwareAccelerated && Vector<T>.IsSupported && op.CanVectorize)
        {
            var vectors = MemoryMarshal.Cast<T, Vector<T>>(input);
            var output = MemoryMarshal.Cast<T, Vector<T>>(destination);
            var operand = new Vector<T>(scalar);
            for (var j = 0; j < vectors.Length; j++)
                output[j] = op.Apply(vectors[j], operand);
            i = vectors.Length * Vector<T>.Count;
        }

        for (; i < input.Length; i++)
            destination[i] = op.Apply(input[i], scalar);
    }
}
