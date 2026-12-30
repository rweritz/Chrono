using Operation = Aion.Benchmark.ProfileMatrix.Operation;

namespace Aion.Benchmark;

internal sealed record ProfileShape(string Name, int Span = 4096, double Occupancy = 1, int Run = 1, int Palette = 0,
    Granularity Granularity = Granularity.QuaterHour, bool Clustered = false)
{
    // A null profile uses the irregular factory with exactly the same instants.
    // Truly off-grid events are a separate case with no regular counterpart.
    public IEnumerable<TimeSeriesProfile?> Implementations
    {
        get
        {
            if (Granularity != Granularity.NonStandard)
                foreach (var profile in Enum.GetValues<TimeSeriesProfile>())
                    yield return profile;
            yield return null;
        }
    }
}

internal sealed class ProfileWorkload
{
    internal static readonly ProfileShape[] Shapes =
    [
        new("Small", Span: 128, Run: 17),
        new("Varying"),
        new("Constant", Palette: 1),
        new("Runs16", Run: 16),
        new("Runs97", Run: 97),
        new("Alternating", Palette: 2),
        new("Cycle4", Palette: 4),
        new("Cycle8", Palette: 8),
        new("Gaps01", Occupancy: 0.01),
        new("Gaps10", Occupancy: 0.1),
        new("Gaps50", Occupancy: 0.5),
        new("Gaps90", Occupancy: 0.9),
        new("Gaps50Runs", Occupancy: 0.5, Run: 97),
        new("Wide", Span: 65536, Occupancy: 1d / 1024),
        new("Clusters", Span: 1 << 20, Occupancy: 1d / 256, Clustered: true),
        new("Monthly", Span: 1024, Run: 6, Granularity: Granularity.Month),
        new("LargeRuns", Span: 65536, Run: 97),
        new("LargeGaps", Span: 65536, Occupancy: 0.1, Run: 97),
        new("LargeVarying", Span: 65536),
        new("OffGrid", Occupancy: 0.5, Granularity: Granularity.NonStandard)
    ];

    private readonly TimeSeriesProfile? _profile;
    private const int RandomInsertLimit = 4096;

    public ProfileShape Shape { get; }
    public string Series => _profile?.ToString() ?? "Irregular";
    public int Points => _hits.Length;
    public (long Bytes, int Arrays) Buffers { get; }
    public long BeforeOptimizeBytes { get; }
    public long? RandomBufferBytes { get; }

    private readonly DateTimeOffset[] _times;
    private readonly int[] _hits;
    private readonly int[] _shuffled;
    private readonly int[] _misses;
    private readonly int[] _all;
    private readonly double[] _values;
    public TimeSeries<double> Source { get; }
    public TimeSeries<double> Right { get; }
    public TimeSeries<double> OtherMask { get; }
    private double _sum;
    private TimeSpan _range;
    private TimeSeriesStatistics _statistics;

    public ProfileWorkload(ProfileShape shape, TimeSeriesProfile? profile)
    {
        Shape = shape;
        _profile = profile;
        var n = shape.Span;
        _times = Enumerable.Range(0, n + 1).Select(Time).ToArray();
        _values = Enumerable.Range(0, n).Select(i => Value(i)).ToArray();
        _all = Enumerable.Range(0, n).ToArray();
        _hits = PresentIndices(715);
        _shuffled = [.. _hits];
        new Random(716).Shuffle(_all);
        new Random(717).Shuffle(_shuffled);
        _misses = _all.Except(_hits).ToArray();

        Source = Build(_hits);
        BeforeOptimizeBytes = ProfileMatrix.MeasureBuffers(Source).Bytes;
        Source.Optimize();
        Buffers = ProfileMatrix.MeasureBuffers(Source);
        if (Points <= RandomInsertLimit)
            RandomBufferBytes = ProfileMatrix.MeasureBuffers(RandomInsert()).Bytes;
        Right = Build(_hits, right: true);
        Right.Optimize();
        OtherMask = Points == n ? Right : Build(PresentIndices(718), right: true);
        if (OtherMask != Right) OtherMask.Optimize();

        // Validate identical input geometry, values and misses before timing anything.
        if (Source.Count != Points || Right.Count != Points || OtherMask.Count != Points)
            throw new InvalidOperationException($"Unexpected count for {Series} on {shape.Name}.");
        var cursor = 0;
        for (var i = 0; i < n; i++)
        {
            var hit = cursor < Points && _hits[cursor] == i;
            if (Source.TryGetValue(_times[i], out var value) != hit || (hit && value != _values[i]) ||
                Right.TryGetValue(_times[i], out var other) != hit || (hit && other != Value(i, true)))
                throw new InvalidOperationException($"Unexpected input for {Series} on {shape.Name} at {i}.");
            if (hit) cursor++;
        }
    }

    private DateTimeOffset Time(int i) => Shape.Granularity switch
    {
        Granularity.Month => DateTimeOffset.UnixEpoch.AddMonths(i),
        // Vary the offset inside the first five minutes. Each event still has
        // a distinct five-minute target bucket for collision-free resampling.
        Granularity.NonStandard => DateTimeOffset.UnixEpoch.AddMinutes(15 * i).AddSeconds(1 + i * 17 % 293),
        _ => DateTimeOffset.UnixEpoch.AddMinutes(15 * i)
    };

    private int[] PresentIndices(int seed)
    {
        var count = (int)Math.Round(Shape.Span * Shape.Occupancy);
        if (count == Shape.Span) return Enumerable.Range(0, count).ToArray();
        // Always include both endpoints so storage spans and miss domains are equal.
        if (Shape.Clustered)
        {
            // One occupied 64-slot block per 16,384 slots. Independent cluster
            // positions for the second mask, with the same first and last blocks.
            var random = new Random(seed);
            var positions = new int[count];
            for (var i = 0; i < count; i += 64)
            {
                var block = i == 0 ? 0 : i == count - 64 ? 255 : random.Next(256);
                for (var j = 0; j < 64; j++)
                    positions[i + j] = i * 256 + block * 64 + j;
            }
            return positions;
        }
        var interior = Enumerable.Range(1, Shape.Span - 2).ToArray();
        new Random(seed).Shuffle(interior);
        return [0, .. interior.Take(count - 2).Order(), Shape.Span - 1];
    }

    private double Value(int i, bool right = false)
    {
        var run = (i + (right ? Shape.Run / 2 : 0)) / Shape.Run;
        return (right ? 3d : 1d) + (Shape.Palette == 0 ? run : run % Shape.Palette);
    }

    private TimeSeries<double> Empty(bool truncate = false)
    {
        if (_profile is null) return TimeSeries<double>.CreateIrregular(Points);
        if (!truncate) return TimeSeries<double>.Create(Shape.Granularity, _profile.Value, Shape.Span);
        return TimeSeries<double>.Create(Shape.Granularity, new TimeSeriesOptions
        {
            Profile = _profile.Value, AlignMode = AlignMode.Truncate, Capacity = Shape.Span
        });
    }

    private TimeSeries<double> Build(int[] indices, bool right = false, DateTimeOffset[]? offGrid = null)
    {
        var series = Empty(offGrid is not null);
        var timestamps = offGrid ?? _times;
        foreach (var i in indices)
            series.Set(timestamps[i], right ? Value(i, true) : _values[i]);
        return series;
    }

    internal TimeSeries<double> BuildRight(TimeSeriesProfile profile, bool differentMask = false)
    {
        var series = TimeSeries<double>.Create(Shape.Granularity, profile, Shape.Span);
        var indices = differentMask ? PresentIndices(718) : _hits;
        foreach (var i in indices)
            series.Set(_times[i], Value(i, true));
        series.Optimize();
        return series;
    }

    private static double Lookup(TimeSeries<double> series, int[] indices, DateTimeOffset[] times)
    {
        double sum = 0;
        foreach (var i in indices)
            if (series.TryGetValue(times[i], out var value))
                sum += value;
        return sum;
    }

    internal TimeSeries<double> OrderedInsert() => Build(_hits);
    internal TimeSeries<double> RandomInsert() => Build(_shuffled);
    internal double OrderedLookup() => Lookup(Source, _hits, _times);
    internal double RandomLookup() => Lookup(Source, _shuffled, _times);
    internal double MissLookup() => Lookup(Source, _misses, _times);
    internal double MixedLookup() => Lookup(Source, _all, _times);

    internal double Enumerate()
    {
        double sum = 0;
        foreach (var point in Source.GetPoints()) sum += point.Value;
        return sum;
    }

    internal double GetRuns()
    {
        double sum = 0;
        foreach (var run in Source.GetRuns()) sum += run.Value;
        return sum;
    }

    internal TimeSeries<double> SegmentFill()
    {
        var series = Empty();
        series.SetSegment(_times[0], _times[^1], -1d);
        return series;
    }

    internal IEnumerable<Operation> Operations()
    {
        var n = Shape.Span;
        var source = Source;
        var edits = _shuffled.Take(64).ToArray();
        void Reset()
        {
            source = OrderedInsert();
            source.Optimize();
        }

        // Skip the quadratic out-of-order irregular build at the largest sizes.
        yield return new("OrderedInsert", Points, () => OrderedInsert());
        yield return new("OrderedInsertAndOptimize", Points, () => OrderedInsert().Optimize());
        yield return new("Optimize", Points, () => source.Optimize(), () => source = OrderedInsert());
        if (Points <= RandomInsertLimit)
        {
            yield return new("RandomInsert", Points, () => RandomInsert());
            yield return new("OptimizeRandom", Points, () => source.Optimize(), () => source = RandomInsert());
            yield return new("RandomInsertAndOptimize", Points, () => RandomInsert().Optimize());
        }

        yield return new("RandomUpdate", edits.Length, () =>
        {
            foreach (var i in edits) source.Set(_times[i], -1d);
        }, Reset);
        yield return new("Remove", edits.Length, () =>
        {
            foreach (var i in edits) source.Remove(_times[i]);
        }, Reset);
        yield return new("Enumerate", Points, () => _sum = Enumerate());
        var left = Time(-1);
        yield return new("GrowLeft", 1, () => source.Set(left, -1d), Reset);
        yield return new("GrowRight", 1, () => source.Set(_times[n], -1d), Reset);
        yield return new("Clear", Points, () => source.Clear(), Reset);
        var length = Math.Min(2048, n / 2);
        yield return new("RemoveSegment", length, () => source.RemoveSegment(_times[31], _times[31 + length]), Reset);
        if (_profile.HasValue)
        {
            yield return new("GetRuns", Points, () => _sum = GetRuns());
            yield return new("SegmentFill", n, () => SegmentFill());
            yield return new("SegmentEdit", 64, () => source.SetSegment(_times[31], _times[95], -1d), Reset);
            if (n >= 1024)
                yield return new("LongSegmentEdit", length, () => source.SetSegment(_times[31], _times[31 + length], -1d), Reset);
        }

        yield return new("OrderedLookup", Points, () => _sum = OrderedLookup());
        yield return new("RandomLookup", Points, () => _sum = RandomLookup());
        if (_misses.Length > 0)
        {
            yield return new("MissLookup", _misses.Length, () => _sum = MissLookup());
            yield return new("MixedLookup", n, () => _sum = MixedLookup());
        }

        yield return new("Bounds", 2, () => _range = Source.MaxDate - Source.MinDate);
        yield return new("GetStatistics", Points, () => _statistics = Source.GetStatistics());
        if (Shape.Granularity == Granularity.Month && _profile.HasValue)
        {
            var offGrid = _times.Select(t => t.AddDays(10)).ToArray();
            var truncate = Build(_hits, offGrid: offGrid);
            truncate.Optimize();
            yield return new("TruncateInsert", Points, () => Build(_hits, offGrid: offGrid));
            yield return new("TruncateLookup", Points, () => _sum = Lookup(truncate, _shuffled, offGrid));
        }

        foreach (var operation in Calculations()) yield return operation;
    }

    private IEnumerable<Operation> Calculations()
    {
        var target = Shape.Granularity == Granularity.Month ? Granularity.Year : Granularity.Hour;
        var finer = Shape.Granularity == Granularity.Month ? Granularity.Day : Granularity.FiveMinutes;
        yield return new("ScalarAdd", Points, () => TimeSeriesMath.Add(Source, 2d));
        yield return new("ScalarSubtract", Points, () => TimeSeriesMath.Subtract(Source, 2d));
        yield return new("ScalarMultiply", Points, () => TimeSeriesMath.Multiply(Source, 1.5d));
        yield return new("ScalarDivide", Points, () => TimeSeriesMath.Divide(Source, 2d));
        yield return new("BinaryAdd", Points, () => TimeSeriesMath.Add(Source, Right));
        yield return new("BinarySubtract", Points, () => TimeSeriesMath.Subtract(Source, Right));
        yield return new("BinaryMultiply", Points, () => TimeSeriesMath.Multiply(Source, Right));
        yield return new("BinaryDivide", Points, () => TimeSeriesMath.Divide(Source, Right));
        yield return new("ThrowMatched", Points, () => TimeSeriesMath.Add(Source, Right, MissingValuePolicy.Throw));
        yield return new("UnionWithZero", Points, () => TimeSeriesMath.Add(Source, OtherMask, MissingValuePolicy.UnionWithZero));
        if (Points < Shape.Span)
            yield return new("Intersection", Points, () => TimeSeriesMath.Add(Source, OtherMask));
        if (_profile.HasValue)
        {
            foreach (var profile in Enum.GetValues<TimeSeriesProfile>())
            {
                if (profile == _profile) continue;
                var other = BuildRight(profile);
                yield return new($"AddWith{profile}", Points, () => TimeSeriesMath.Add(Source, other));
            }
        }

        yield return new("Sum", Points, () => TimeSeriesAggregation.Sum(Source, target));
        yield return new("Average", Points, () => TimeSeriesAggregation.Average(Source, target));
        yield return new("Min", Points, () => TimeSeriesAggregation.Min(Source, target));
        yield return new("Max", Points, () => TimeSeriesAggregation.Max(Source, target));
        yield return new("Count", Points, () => TimeSeriesAggregation.Count(Source, target));
        yield return new("Resample", Points, () => TimeSeriesAggregation.Resample(Source, finer));
    }
}
