using BenchmarkDotNet.Attributes;
using Chrono.TimeSeries.Prototypes;

namespace Chrono.TimeSeries.Benchmark;

[MemoryDiagnoser]
public class SlotStorageBenchmarks
{
    public enum Layout { Dense, Clusters, Spread }
    public enum Backend { Contiguous, Sorted, Chunk64, Chunk512 }

    [ParamsAllValues]
    public Layout Data { get; set; }
    [ParamsAllValues]
    public Backend Storage { get; set; }

    private DateTimeOffset[] _times = null!;
    private DateTimeOffset[] _queries = null!;
    private object _left = null!;
    private object _right = null!;

    private static DateTimeOffset At(int slot) => DateTimeOffset.UnixEpoch.AddMinutes(5 * slot);

    [GlobalSetup]
    public void Setup()
    {
        var count = Data == Layout.Dense ? 8192 : 2048;
        _times = Enumerable.Range(0, count).Select(i => At(Data switch
        {
            Layout.Dense => i,
            Layout.Clusters => i / 64 * 3392 + i % 64,
            _ => i * 51
        })).ToArray();
        var random = new Random(108);
        _queries = random.GetItems(_times, 2048).Concat(
            Enumerable.Range(0, 2048).Select(_ => At(random.Next(105120)))).ToArray();
        random.Shuffle(_queries);
        _left = Build();
        _right = Build();
    }

    [Benchmark]
    public object Build()
    {
        if (Storage == Backend.Contiguous)
        {
            var slots = new SlotTimeSeries<double>(Period.FiveMinutes);
            foreach (var t in _times)
                slots.Set(t, 1);
            return slots;
        }
        if (Storage == Backend.Sorted)
        {
            var sorted = new SortedArrayTimeSeries<double>(Period.FiveMinutes);
            foreach (var t in _times)
                sorted.Set(t, 1);
            return sorted;
        }
        var chunks = new ChunkedSlots(Storage == Backend.Chunk64 ? 64 : 512);
        foreach (var t in _times)
            chunks.Set(t, 1);
        return chunks;
    }

    [Benchmark]
    public double RandomReads()
    {
        double sum = 0;
        switch (_left)
        {
            case SlotTimeSeries<double> slots:
                foreach (var t in _queries)
                    if (slots.TryGetValue(t, out var v))
                        sum += v;
                break;
            case SortedArrayTimeSeries<double> sorted:
                foreach (var t in _queries)
                    if (sorted.TryGetValue(t, out var v))
                        sum += v;
                break;
            case ChunkedSlots chunks:
                foreach (var t in _queries)
                    if (chunks.TryGetValue(t, out var v))
                        sum += v;
                break;
        }
        return sum;
    }

    [Benchmark]
    public double Scan()
    {
        var points = _left is ChunkedSlots chunks
            ? chunks.GetPoints()
            : ((IReadOnlySparseTimeSeries<double>)_left).GetPoints();
        double sum = 0;
        foreach (var point in points)
            sum += point.Value;
        return sum;
    }

    [Benchmark]
    public object Add() => _left switch
    {
        SlotTimeSeries<double> slots => TimeSeriesMath.Add(slots, (SlotTimeSeries<double>)_right),
        SortedArrayTimeSeries<double> sorted => TimeSeriesMath.Add(sorted, (SortedArrayTimeSeries<double>)_right),
        ChunkedSlots chunks => chunks.AddIntersection((ChunkedSlots)_right),
        _ => throw new InvalidOperationException()
    };
}
