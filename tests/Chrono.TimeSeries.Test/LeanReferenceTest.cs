using System.Text.Json;
using System.Text.Json.Serialization;
using FluentAssertions;
using FluentAssertions.Execution;

namespace Chrono.TimeSeries.Test;

public class LeanReferenceTest
{
    private static readonly JsonSerializerOptions _json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private record Step(int Start, int EndExclusive, int Value, int[] Reads, int?[] Points);
    private record StepwiseCase(int Size, int Initial, Step[] Steps);
    private record GeometryCase(string Period, bool Months, long Offset, long Slot, long Floor);
    private record Change(int Index, int? Value);
    private record SparseCase(Change[] Left, Change[] Right, int?[] LeftReads, int?[] RightReads,
        int?[] Intersection, int?[] Union, int?[] Sums);

    private static T[] Cases<T>(string name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "vectors", $"{name}.json");
        var cases = JsonSerializer.Deserialize<T[]>(File.ReadAllText(path), _json);
        cases.Should().NotBeNullOrEmpty();
        return cases!;
    }

    private static DateTimeOffset At(int slot) => DateTimeOffset.UnixEpoch.AddMinutes(5 * slot);

    [Fact]
    public void SegmentWrites_ShouldMatchLeanReadsAndCanonicalChangePointsAfterEveryWrite()
    {
        foreach (var (index, row) in Cases<StepwiseCase>("stepwise").Index())
        {
            var series = new StepwiseTimeSeries<int>(Period.FiveMinutes, At(0), At(row.Size - 1), row.Initial);
            row.Steps.Should().NotBeEmpty();
            foreach (var (number, step) in row.Steps.Index())
            {
                using var scope = new AssertionScope($"stepwise case {index}, write {number}");
                series.SetSegment(At(step.Start), At(step.EndExclusive), step.Value);

                series.LogicalSlotCount.Should().Be(row.Size);
                Enumerable.Range(0, row.Size).Select(i => series[At(i)]).Should().Equal(step.Reads);
                step.Points.Should().HaveCount(row.Size);
                series.GetChangePoints().Should().Equal(StoredPoints(step.Points, 1));
            }
        }
    }

    [Fact]
    public void PeriodGeometry_ShouldMatchLeanOnBothSidesOfTheAnchor()
    {
        foreach (var row in Cases<GeometryCase>("geometry"))
        {
            using var scope = new AssertionScope($"{row.Period} offset {row.Offset}");
            var period = Enum.Parse<Period>(row.Period);
            var anchor = period == Period.Week ? DateTimeOffset.UnixEpoch.AddDays(4) : DateTimeOffset.UnixEpoch;
            DateTimeOffset Shift(long offset) =>
                row.Months ? anchor.AddMonths(checked((int)offset)) : anchor.AddTicks(offset);

            var timestamp = Shift(row.Offset);
            var expected = Shift(row.Floor);
            PeriodGeometry.FloorToBucket(timestamp, period).Should().Be(expected);
            PeriodGeometry.FromSlot(row.Slot, period).Should().Be(expected);
            PeriodGeometry.ToSlot(expected, period).Should().Be(row.Slot);
            PeriodGeometry.IsAligned(timestamp, period).Should().Be(row.Offset == row.Floor);
        }
    }

    [Fact]
    public void SparseStorageAdditionAndSums_ShouldMatchLeanAcrossBackends()
    {
        foreach (var (index, row) in Cases<SparseCase>("sparse").Index())
        {
            foreach (var left in CreateBackends())
            {
                using var scope = new AssertionScope($"sparse case {index}, {left.GetType().Name}");
                Replay(left, row.Left);
                CheckSparse(left, row.LeftReads, 1);
                CheckSparse(TimeSeriesAggregation.Sum(left, Period.QuaterHour), row.Sums, 3);

                foreach (var right in CreateBackends())
                {
                    using var pair = new AssertionScope($"right {right.GetType().Name}");
                    Replay(right, row.Right);
                    CheckSparse(right, row.RightReads, 1);
                    CheckSparse(TimeSeriesMath.Add(left, right, MissingValuePolicy.Intersection), row.Intersection, 1);
                    CheckSparse(TimeSeriesMath.Add(left, right, MissingValuePolicy.UnionWithZero), row.Union, 1);
                }
            }
        }
    }

    private static ISparseTimeSeries<int>[] CreateBackends() =>
    [
        new SortedArrayTimeSeries<int>(Period.FiveMinutes),
        new FixedSlotTimeSeries<int>(Period.FiveMinutes),
        new DynamicSlotTimeSeries<int>(Period.FiveMinutes)
    ];

    private static void Replay(ISparseTimeSeries<int> series, Change[] changes)
    {
        foreach (var change in changes)
        {
            if (change.Value is int value)
                series[At(change.Index)] = value;
            else
                series.Remove(At(change.Index));
        }
    }

    private static void CheckSparse(IReadOnlySparseTimeSeries<int> series, int?[] expected, int stride)
    {
        series.GetPoints().Should().Equal(StoredPoints(expected, stride));
        foreach (var (i, value) in expected.Index())
        {
            var found = series.TryGetValue(At(i * stride), out var actual);
            found.Should().Be(value.HasValue, "slot {0} must preserve presence", i);
            if (found)
                actual.Should().Be(value, "slot {0} must match Lean", i);
        }
    }

    private static IEnumerable<TimeSeriesPoint<int>> StoredPoints(int?[] values, int stride) =>
        values.Index().Where(p => p.Item.HasValue)
            .Select(p => new TimeSeriesPoint<int>(At(p.Index * stride), p.Item!.Value));
}
