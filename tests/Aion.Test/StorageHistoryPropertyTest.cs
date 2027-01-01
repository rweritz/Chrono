using System.Globalization;
using FluentAssertions;
using FluentAssertions.Execution;
using FsCheck;
using FsCheck.Fluent;
using Microsoft.FSharp.Core;

namespace Aion.Test;

public class StorageHistoryPropertyTest
{
    private const int DefaultSampleCount = 100;
    private const int MaxHistoryLength = 32;
    private const int MinValue = -1000;
    private const int MaxValue = 1000;

    private static readonly TimeSeriesProfile[] _profiles =
    [
        TimeSeriesProfile.Performance,
        TimeSeriesProfile.Balanced,
        TimeSeriesProfile.MemoryEfficient
    ];

    private static readonly int[] _boundarySlots =
    [
        -65, -64, -63, -1, 0, 1, 62, 63, 64, 65, 127, 128
    ];

    private static readonly int[] _fixedProbeSlots =
    [
        -65, -64, -63, -1, 0, 1, 63, 64, 65
    ];

    public enum HistoryOperation
    {
        Set,
        Overwrite,
        Remove
    }

    public readonly record struct HistoryStep(HistoryOperation Operation, int Slot, int Value)
    {
        public override string ToString() => Operation switch
        {
            HistoryOperation.Set => $"set({Slot})={Value}",
            HistoryOperation.Overwrite => $"overwrite({Slot})={Value}",
            HistoryOperation.Remove => $"remove({Slot})",
            _ => $"{Operation}({Slot})"
        };
    }

    public sealed record HistoryPair(HistoryStep[] Left, HistoryStep[] Right)
    {
        public override string ToString() =>
            $"Left=[{string.Join(", ", Left)}]; Right=[{string.Join(", ", Right)}]";
    }

    public static TheoryData<TimeSeriesProfile> RegularProfiles()
    {
        var data = new TheoryData<TimeSeriesProfile>();
        foreach (var profile in _profiles)
            data.Add(profile);
        return data;
    }

    public static TheoryData<TimeSeriesProfile, TimeSeriesProfile> RegularProfilePairs()
    {
        var data = new TheoryData<TimeSeriesProfile, TimeSeriesProfile>();
        foreach (var left in _profiles)
        foreach (var right in _profiles)
            data.Add(left, right);
        return data;
    }

    [Fact]
    public void GeneratedStorageHistories_ShouldMatchIndependentExpectationsAcrossAllProfilePairs()
    {
        var config = CreateConfig();
        var property = Prop.ForAll(HistoryPairArbitrary(), VerifyHistoryPairAcrossAllProfilePairs);
        Check.One(config, property);
    }

    [Theory]
    [MemberData(nameof(RegularProfiles))]
    public void Remove_AtSlot64ShouldPreserveObservationsInSlots0Through63(TimeSeriesProfile profile)
    {
        foreach (var capacity in new[] { 0, 64 })
        {
            using var scope = new AssertionScope($"profile={profile}, capacity={capacity}");
            var series = TimeSeries<int>.Create(Granularity.FiveMinutes, profile, capacity: capacity);
            series.Set(At(0), 11);
            series.Set(At(63), 0);

            series.Remove(At(64)).Should().BeFalse();
            series.Remove(At(-1)).Should().BeFalse();

            var expected = new SortedDictionary<int, int>
            {
                [0] = 11,
                [63] = 0
            };
            int[] probes = [-2, -1, 0, 1, 62, 63, 64, 65];

            AssertMatchesReference(series, expected, probes, "before Optimize");
            series.Optimize();
            AssertMatchesReference(series, expected, probes, "after Optimize");
        }
    }

    [Theory]
    [MemberData(nameof(RegularProfilePairs))]
    public void Slot63And64Boundary_ShouldPreserveStoredZeroAndGapsAcrossProfilePairs(
        TimeSeriesProfile leftProfile, TimeSeriesProfile rightProfile)
    {
        var pair = new HistoryPair(
            Left:
            [
                new(HistoryOperation.Set, 0, 10),
                new(HistoryOperation.Set, 63, 0),
                new(HistoryOperation.Remove, 64, 0),
                new(HistoryOperation.Set, 64, 7),
                new(HistoryOperation.Remove, 64, 0),
                new(HistoryOperation.Overwrite, 63, 0)
            ],
            Right:
            [
                new(HistoryOperation.Set, 63, 5),
                new(HistoryOperation.Set, 64, 0),
                new(HistoryOperation.Remove, 63, 0),
                new(HistoryOperation.Set, 0, -10)
            ]);

        VerifyHistoryPair(pair, leftProfile, rightProfile);
    }

    [Theory]
    [MemberData(nameof(RegularProfilePairs))]
    public void NegativeSlotsAndSparseWindows_ShouldMatchIndependentExpectationsAcrossProfilePairs(
        TimeSeriesProfile leftProfile, TimeSeriesProfile rightProfile)
    {
        var pair = new HistoryPair(
            Left:
            [
                new(HistoryOperation.Set, -1089, 0),
                new(HistoryOperation.Set, -65, -4),
                new(HistoryOperation.Set, -64, 6),
                new(HistoryOperation.Overwrite, -64, 0),
                new(HistoryOperation.Set, -1, 12),
                new(HistoryOperation.Set, 64, -12),
                new(HistoryOperation.Remove, -65, 0)
            ],
            Right:
            [
                new(HistoryOperation.Set, -1089, 3),
                new(HistoryOperation.Set, -64, 0),
                new(HistoryOperation.Set, -1, -12),
                new(HistoryOperation.Set, 63, 0),
                new(HistoryOperation.Set, 1090, 9),
                new(HistoryOperation.Remove, 64, 0)
            ]);

        VerifyHistoryPair(pair, leftProfile, rightProfile);
    }

    private static DateTimeOffset At(int slot) => DateTimeOffset.UnixEpoch.AddMinutes(5L * slot);

    private static Config CreateConfig()
    {
        var maxTest = ReadSampleCount();
        var config = Config.QuickThrowOnFailure
            .WithMaxTest(maxTest)
            .WithQuietOnSuccess(true);

        var replay = ReadReplay();
        if (replay is not null)
            config = config.WithReplay(FSharpOption<Replay>.Some(replay));

        return config;
    }

    private static int ReadSampleCount()
    {
        var raw = Environment.GetEnvironmentVariable("AION_FSCHECK_MAX_TEST");
        if (string.IsNullOrWhiteSpace(raw))
            return DefaultSampleCount;

        if (!int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) || count < 1)
            throw new InvalidOperationException($"AION_FSCHECK_MAX_TEST must be a positive integer, got '{raw}'.");

        return count;
    }

    private static Replay? ReadReplay()
    {
        var raw = Environment.GetEnvironmentVariable("AION_FSCHECK_REPLAY");
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var trimmed = raw.Trim().Trim('(', ')');
        var parts = trimmed.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 2 or > 3
            || !ulong.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var seed)
            || !ulong.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var gamma))
        {
            throw new InvalidOperationException(
                $"AION_FSCHECK_REPLAY must be '<seed>,<gamma>' or '<seed>,<gamma>,<size>', got '{raw}'.");
        }

        var size = FSharpOption<int>.None;
        if (parts.Length == 3)
        {
            if (!int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedSize) || parsedSize < 0)
                throw new InvalidOperationException($"AION_FSCHECK_REPLAY size must be a non-negative integer, got '{raw}'.");
            size = FSharpOption<int>.Some(parsedSize);
        }

        return new Replay(new Rnd(seed, gamma), size);
    }

    private static Arbitrary<HistoryPair> HistoryPairArbitrary() =>
        Arb.From(HistoryPairGenerator(), ShrinkHistoryPair);

    private static Gen<HistoryPair> HistoryPairGenerator() =>
        from left in HistoryGenerator()
        from right in HistoryGenerator()
        select new HistoryPair(left, right);

    private static Gen<HistoryStep[]> HistoryGenerator() =>
        from length in Gen.Choose(0, MaxHistoryLength)
        from mode in Gen.Frequency(
            (3, Gen.Constant(0)), // general mixed window
            (2, Gen.Constant(1)), // 64-slot word-boundary window (0..63 + 64)
            (2, Gen.Constant(2)), // negative window
            (1, Gen.Constant(3))) // sparse distant multi-page window
        from anchor in mode switch
        {
            1 => Gen.Constant(0),
            2 => Gen.Choose(-140, -1),
            3 => Gen.OneOf(Gen.Choose(-1100, -1000), Gen.Choose(1000, 1100)),
            _ => Gen.Choose(-70, 70)
        }
        from rawSteps in Gen.ListOf(RawStepGenerator(mode, anchor), length)
        select MaterializeHistory(rawSteps);

    private readonly record struct RawStep(int Kind, int Slot, int Value, int TargetIndex);

    private static Gen<RawStep> RawStepGenerator(int mode, int anchor) =>
        from kind in Gen.Frequency(
            (5, Gen.Constant(0)), // set
            (3, Gen.Constant(1)), // overwrite
            (3, Gen.Constant(2))) // remove
        from slot in SlotGenerator(mode, anchor, kind)
        from value in ValueGenerator()
        from targetIndex in Gen.Choose(0, MaxHistoryLength)
        select new RawStep(kind, slot, value, targetIndex);

    private static Gen<int> SlotGenerator(int mode, int anchor, int kind) => mode switch
    {
        1 when kind == 2 => Gen.Frequency(
            (3, Gen.Elements(64, -1, 63, 0)),
            (2, Gen.Choose(0, 64))),
        1 => Gen.Frequency(
            (3, Gen.Elements(0, 1, 62, 63)),
            (2, Gen.Choose(0, 63))),
        2 => Gen.Frequency(
            (3, Gen.Elements(-65, -64, -63, -1)),
            (4, Gen.Choose(anchor - 70, -1))),
        3 => Gen.Frequency(
            (3, Gen.Choose(anchor - 16, anchor + 16)),
            (2, Gen.Elements(_boundarySlots)),
            (2, Gen.Choose(-1100, 1100))),
        _ => Gen.Frequency(
            (4, Gen.Elements(_boundarySlots)),
            (4, Gen.Choose(anchor - 70, anchor + 70)),
            (2, Gen.Choose(-140, 140)),
            (1, Gen.Choose(-1100, 1100)))
    };

    private static Gen<int> ValueGenerator() =>
        Gen.Frequency(
            (3, Gen.Constant(0)),
            (1, Gen.Elements(-1000, -1, 1, 1000)),
            (4, Gen.Choose(MinValue, MaxValue)));

    private static HistoryStep[] MaterializeHistory(IList<RawStep> rawSteps)
    {
        var steps = new HistoryStep[rawSteps.Count];
        var writtenSlots = new List<int>(rawSteps.Count);

        for (var i = 0; i < rawSteps.Count; i++)
        {
            var raw = rawSteps[i];
            if (raw.Kind == 1 && writtenSlots.Count > 0)
            {
                var slot = writtenSlots[raw.TargetIndex % writtenSlots.Count];
                steps[i] = new HistoryStep(HistoryOperation.Overwrite, slot, raw.Value);
            }
            else if (raw.Kind == 2)
            {
                var slot = writtenSlots.Count > 0 && (raw.TargetIndex & 1) == 0
                    ? writtenSlots[(raw.TargetIndex >> 1) % writtenSlots.Count]
                    : raw.Slot;
                steps[i] = new HistoryStep(HistoryOperation.Remove, slot, 0);
            }
            else
            {
                steps[i] = new HistoryStep(HistoryOperation.Set, raw.Slot, raw.Value);
                writtenSlots.Add(raw.Slot);
            }
        }

        return steps;
    }

    private static IEnumerable<HistoryPair> ShrinkHistoryPair(HistoryPair pair)
    {
        foreach (var left in ShrinkSteps(pair.Left))
            yield return new HistoryPair(left, pair.Right);

        foreach (var right in ShrinkSteps(pair.Right))
            yield return new HistoryPair(pair.Left, right);
    }

    private static IEnumerable<HistoryStep[]> ShrinkSteps(HistoryStep[] steps)
    {
        if (steps.Length == 0)
            yield break;

        yield return [];

        if (steps.Length > 2)
        {
            var mid = steps.Length / 2;
            yield return steps[..mid];
            yield return steps[mid..];
        }

        for (var i = 0; i < steps.Length; i++)
        {
            var reduced = new HistoryStep[steps.Length - 1];
            Array.Copy(steps, 0, reduced, 0, i);
            Array.Copy(steps, i + 1, reduced, i, steps.Length - i - 1);
            yield return reduced;
        }

        for (var i = 0; i < steps.Length; i++)
        {
            var step = steps[i];
            if (step.Operation == HistoryOperation.Overwrite)
            {
                var copy = (HistoryStep[])steps.Clone();
                copy[i] = step with { Operation = HistoryOperation.Set };
                yield return copy;
            }

            if (step.Operation != HistoryOperation.Remove && step.Value != 0)
            {
                foreach (var shrunkValue in ShrinkIntTowardZero(step.Value))
                {
                    var copy = (HistoryStep[])steps.Clone();
                    copy[i] = step with { Value = shrunkValue };
                    yield return copy;
                }
            }

            if (step.Slot != 0)
            {
                foreach (var shrunkSlot in ShrinkIntTowardZero(step.Slot))
                {
                    var copy = (HistoryStep[])steps.Clone();
                    copy[i] = step with { Slot = shrunkSlot };
                    yield return copy;
                }
            }
        }
    }

    private static IEnumerable<int> ShrinkIntTowardZero(int value)
    {
        yield return 0;
        var candidate = value / 2;
        if (candidate != 0 && candidate != value)
            yield return candidate;
        var stepTowardZero = value > 0 ? value - 1 : value + 1;
        if (stepTowardZero != 0 && stepTowardZero != candidate && stepTowardZero != value)
            yield return stepTowardZero;
    }

    private static void VerifyHistoryPairAcrossAllProfilePairs(HistoryPair pair)
    {
        foreach (var leftProfile in _profiles)
        foreach (var rightProfile in _profiles)
            VerifyHistoryPair(pair, leftProfile, rightProfile);
    }

    private static void VerifyHistoryPair(
        HistoryPair pair,
        TimeSeriesProfile leftProfile,
        TimeSeriesProfile rightProfile)
    {
        using var scope = new AssertionScope($"profiles=({leftProfile}, {rightProfile})");

        var left = TimeSeries<int>.Create(Granularity.FiveMinutes, leftProfile);
        var right = TimeSeries<int>.Create(Granularity.FiveMinutes, rightProfile);

        var expectedLeft = ReplayHistory(left, pair.Left, "left");
        var expectedRight = ReplayHistory(right, pair.Right, "right");
        var expectedIntersection = ComputeIntersection(expectedLeft, expectedRight);
        var expectedUnion = ComputeUnionWithZero(expectedLeft, expectedRight);
        var probes = CollectProbeSlots(pair);
        var expectedResultProfile = (TimeSeriesProfile)Math.Max((int)leftProfile, (int)rightProfile);

        VerifyPairState(
            left, right,
            expectedLeft, expectedRight,
            expectedIntersection, expectedUnion,
            expectedResultProfile, probes,
            phase: "before Optimize");

        left.Optimize();
        right.Optimize();

        VerifyPairState(
            left, right,
            expectedLeft, expectedRight,
            expectedIntersection, expectedUnion,
            expectedResultProfile, probes,
            phase: "after Optimize");
    }

    private static SortedDictionary<int, int> ReplayHistory(
        TimeSeries<int> series,
        HistoryStep[] history,
        string side)
    {
        var expected = new SortedDictionary<int, int>();
        for (var i = 0; i < history.Length; i++)
        {
            var step = history[i];
            var timestamp = At(step.Slot);
            switch (step.Operation)
            {
                case HistoryOperation.Set:
                    series.Set(timestamp, step.Value);
                    expected[step.Slot] = step.Value;
                    break;
                case HistoryOperation.Overwrite:
                    series[timestamp] = step.Value;
                    expected[step.Slot] = step.Value;
                    break;
                case HistoryOperation.Remove:
                    var actualRemoved = series.Remove(timestamp);
                    var expectedRemoved = expected.Remove(step.Slot);
                    actualRemoved.Should().Be(expectedRemoved,
                        "{0} step {1} ({2}) Remove result must match independent history", side, i, step);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(history), step.Operation, "Unknown history operation.");
            }
        }

        return expected;
    }

    private static SortedDictionary<int, int> ComputeIntersection(
        SortedDictionary<int, int> left,
        SortedDictionary<int, int> right)
    {
        var result = new SortedDictionary<int, int>();
        foreach (var (slot, leftValue) in left)
        {
            if (right.TryGetValue(slot, out var rightValue))
                result[slot] = checked(leftValue + rightValue);
        }

        return result;
    }

    private static SortedDictionary<int, int> ComputeUnionWithZero(
        SortedDictionary<int, int> left,
        SortedDictionary<int, int> right)
    {
        var result = new SortedDictionary<int, int>();
        foreach (var (slot, leftValue) in left)
            result[slot] = leftValue;

        foreach (var (slot, rightValue) in right)
            result[slot] = checked(result.GetValueOrDefault(slot) + rightValue);

        return result;
    }

    private static int[] CollectProbeSlots(HistoryPair pair)
    {
        var slots = new SortedSet<int>(_fixedProbeSlots);
        foreach (var step in pair.Left)
        {
            slots.Add(step.Slot - 1);
            slots.Add(step.Slot);
            slots.Add(step.Slot + 1);
        }

        foreach (var step in pair.Right)
        {
            slots.Add(step.Slot - 1);
            slots.Add(step.Slot);
            slots.Add(step.Slot + 1);
        }

        return [.. slots];
    }

    private static void VerifyPairState(
        TimeSeries<int> left,
        TimeSeries<int> right,
        SortedDictionary<int, int> expectedLeft,
        SortedDictionary<int, int> expectedRight,
        SortedDictionary<int, int> expectedIntersection,
        SortedDictionary<int, int> expectedUnion,
        TimeSeriesProfile expectedResultProfile,
        int[] probes,
        string phase)
    {
        AssertMatchesReference(left, expectedLeft, probes, $"left {phase}");
        AssertMatchesReference(right, expectedRight, probes, $"right {phase}");

        var intersection = TimeSeriesMath.Add(left, right, MissingValuePolicy.Intersection);
        intersection.Profile.Should().Be(expectedResultProfile, "intersection profile ({0})", phase);
        AssertMatchesReference(intersection, expectedIntersection, probes, $"intersection {phase}");
        intersection.Optimize();
        AssertMatchesReference(intersection, expectedIntersection, probes, $"intersection {phase} optimized");

        var union = TimeSeriesMath.Add(left, right, MissingValuePolicy.UnionWithZero);
        union.Profile.Should().Be(expectedResultProfile, "union profile ({0})", phase);
        AssertMatchesReference(union, expectedUnion, probes, $"union {phase}");
        union.Optimize();
        AssertMatchesReference(union, expectedUnion, probes, $"union {phase} optimized");
    }

    private static void AssertMatchesReference(
        TimeSeries<int> series,
        SortedDictionary<int, int> expected,
        int[] probes,
        string label)
    {
        series.Count.Should().Be(expected.Count, "{0} Count must match independent reference", label);

        var expectedPoints = expected
            .Select(kvp => new TimeSeriesPoint<int>(At(kvp.Key), kvp.Value))
            .ToArray();
        series.GetUtcPoints().Should().Equal(expectedPoints, "{0} ordered points must match independent reference", label);

        if (expectedPoints.Length > 0)
        {
            series.MinDate.Should().Be(expectedPoints[0].Timestamp, "{0} MinDate", label);
            series.MaxDate.Should().Be(expectedPoints[^1].Timestamp, "{0} MaxDate", label);
        }

        foreach (var slot in probes)
        {
            var timestamp = At(slot);
            var hasExpected = expected.TryGetValue(slot, out var expectedValue);
            var hasActual = series.TryGetValue(timestamp, out var actualValue);

            hasActual.Should().Be(hasExpected, "{0} presence at slot {1}", label, slot);
            if (hasExpected)
            {
                actualValue.Should().Be(expectedValue, "{0} TryGetValue at slot {1}", label, slot);
                series[timestamp].Should().Be(expectedValue, "{0} indexer at slot {1}", label, slot);
            }
            else
            {
                actualValue.Should().Be(0, "{0} TryGetValue default out value at missing slot {1}", label, slot);
            }
        }
    }
}
