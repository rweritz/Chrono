using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Chrono.TimeSeries.Benchmark;

/// <summary>
/// A short, interleaved comparison for a large scenario matrix. Use the BenchmarkDotNet
/// benchmarks to investigate small differences or characterize a particular workload.
/// </summary>
internal static class ProfileMatrix
{
    internal sealed record Operation(string Name, int Items, Action Run, Action? Prepare = null);

    public static void Run(string[] args)
    {
#if DEBUG
        throw new InvalidOperationException("Run the matrix in Release mode.");
#else
        if (args is not ["--adaptive-matrix", "--output", var path, ..] ||
            (args.Length != 3 && args is not [_, _, _, "--shape", _]))
            throw new ArgumentException("Expected --adaptive-matrix --output <filename.csv> [--shape <name>]");

        var shapes = args.Length == 3
            ? ProfileWorkload.Shapes
            : [ProfileWorkload.Shapes.Single(s => s.Name == args[4])];

        using var output = new StreamWriter(path);
        output.WriteLine("Shape,Span,Points,Series,Operation,Items,Samples,Invocations,MedianUs,P25Us,P75Us,AllocatedBytes,BufferBytes,Arrays,BeforeOptimizeBytes,RandomBufferBytes");
        foreach (var shape in shapes)
        {
            Console.WriteLine($"Measuring {shape.Name} ({shape.Span} slots)");
            var workloads = shape.Implementations.Select(x => new ProfileWorkload(shape, x)).ToList();
            var groups = workloads.SelectMany(workload =>
                workload.Operations().Select(op => new Measurement(op, workload))).GroupBy(m => m.Op.Name);
            foreach (var group in groups)
            {
                var cases = group.ToArray();
                foreach (var measurement in cases)
                    measurement.WarmUp();

                // Rotate the starting implementation across trials of the same operation.
                for (var trial = 0; trial < Measurement.Trials; trial++)
                    for (var i = 0; i < cases.Length; i++)
                        cases[(i + trial) % cases.Length].Record(trial);

                foreach (var measurement in cases)
                    measurement.Write(output);
            }
            output.Flush();
        }
#endif
    }

    private sealed class Measurement(Operation operation, ProfileWorkload workload)
    {
        public const int Trials = 9;
        public Operation Op => operation;
        private readonly double[] _microseconds = new double[Trials];
        private readonly double[] _bytes = new double[Trials];
        private int _calls = 1;

        public void WarmUp()
        {
            // A mutation gets a fresh fixture before every sample and always runs once.
            // Other operations are calibrated twice to target ~2 ms per measured batch.
            for (var i = 0; i < 3; i++)
            {
                Record(0);
                if (operation.Prepare is null && i != 0)
                    _calls = (int)Math.Clamp(Math.Ceiling(2000 / _microseconds[0]), 1, 2048);
            }
        }

        public void Record(int index)
        {
            operation.Prepare?.Invoke();
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            for (var i = 0; i < _calls; i++)
                operation.Run();
            // Keep the clock's native resolution for short single-invocation mutations.
            _microseconds[index] = (Stopwatch.GetTimestamp() - start) * (1_000_000d / Stopwatch.Frequency) / _calls;
            _bytes[index] = (GC.GetAllocatedBytesForCurrentThread() - allocated) / (double)_calls;
        }

        public void Write(TextWriter output)
        {
            Array.Sort(_microseconds);
            Array.Sort(_bytes);
            var (bytes, arrays) = workload.Buffers;
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{workload.Shape.Name},{workload.Shape.Span},{workload.Points},{workload.Series},{operation.Name},{operation.Items},{Trials},{_calls},{_microseconds[4]:F4},{_microseconds[2]:F4},{_microseconds[6]:F4},{_bytes[4]:F1},{bytes},{arrays},{workload.BeforeOptimizeBytes},{workload.RandomBufferBytes}"));
        }
    }

    // Traverse backing stores outside the timed interval. Count each reachable array's
    // payload at allocated capacity, including arrays held inside dictionary entries
    // and value-type blocks. Object and array headers are excluded for every storage.
    internal static (long Bytes, int Arrays) MeasureBuffers(object root)
    {
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var elementInfo = new Dictionary<Type, (int Size, bool References)>();
        long bytes = 0;
        var arrays = 0;
        Visit(root);
        return (bytes, arrays);

        void Visit(object? instance)
        {
            if (instance is null || !seen.Add(instance)) return;
            if (instance is Array array)
            {
                if (array.Length == 0) return;
                var type = array.GetType().GetElementType()!;
                if (!elementInfo.TryGetValue(type, out var info))
                {
                    info = ((int)typeof(Unsafe).GetMethod(nameof(Unsafe.SizeOf))!.MakeGenericMethod(type).Invoke(null, null)!,
                        (bool)typeof(RuntimeHelpers).GetMethod(nameof(RuntimeHelpers.IsReferenceOrContainsReferences))!
                            .MakeGenericMethod(type).Invoke(null, null)!);
                    elementInfo.Add(type, info);
                }

                bytes += info.Size * array.LongLength;
                arrays++;
                if (info.References)
                    foreach (var item in array)
                        Visit(item);
                return;
            }

            foreach (var field in instance.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
                if (!field.FieldType.IsPrimitive && !field.FieldType.IsEnum)
                    Visit(field.GetValue(instance));
        }
    }
}
