using Chrono.TimeSeries.Named;
using FormulaPoint = Chrono.TimeSeries.TimeSeriesPoint<double>;
using FluentAssertions;
using Xunit;

namespace Chrono.TimeSeries.Formulas.Test;

public sealed class FormulaRollupTest
{
    private static readonly SeriesDescriptor _a = new(Guid.NewGuid(), "a", "A", "m", Granularity.Hour);
    private static readonly SeriesDescriptor _b = new(Guid.NewGuid(), "b", "B", "m", Granularity.Hour);
    private static readonly FormulaEngine _engine = new(new SeriesCatalog([_a, _b]));
    private static readonly DateTime _start = new(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static FormulaPoint P(int hour, double value) => new(_start.AddHours(hour), value);

    private static FormulaPoint[] Run(string text, FormulaPoint[] a, FormulaPoint[]? b = null,
        MissingValuePolicy policy = MissingValuePolicy.Intersection, string? unit = null)
    {
        var formula = _engine.Compile(text, new FormulaOptions(policy, unit));
        return FormulaEngine.Evaluate(formula, new Dictionary<Guid, IEnumerable<FormulaPoint>>
        {
            [_a.Id] = a, [_b.Id] = b ?? []
        }).ToArray();
    }

    [Theory]
    [InlineData("((a - b) * 1.2 + a) / (b + 1)", MissingValuePolicy.Intersection, "ratio")]
    [InlineData("-(a + 2) * (3 + b) + (a - 5) * b", MissingValuePolicy.UnionWithZero, "m2")]
    [InlineData("sum((a - b) * 2, 1d) + average(a + 1, 1d)", MissingValuePolicy.UnionWithZero, null)]
    [InlineData("sum(average(a / 2 + b, 1d), 1w)", MissingValuePolicy.Intersection, null)]
    [InlineData("2 * (a + a) - (a / 2)", MissingValuePolicy.Throw, null)]
    public void BufferedArithmeticMatchesStreamingAcrossPages(string expression, MissingValuePolicy policy, string? unit)
    {
        var a = Enumerable.Range(0, 9000).Where(i => i % 7 != 0).Select(i => P(i, i % 17)).ToArray();
        var b = Enumerable.Range(0, 8990).Where(i => i % 5 != 0).Select(i => P(i, i % 23)).ToArray();
        var bound = _engine.Compile(expression, new FormulaOptions(policy, unit));
        var streamed = FormulaEngine.Evaluate(bound, new Dictionary<Guid, IEnumerable<FormulaPoint>>
        {
            [_a.Id] = a.Select(point => point),
            [_b.Id] = b.Select(point => point)
        }).ToArray();

        Run(expression, a, b, policy, unit).Should().Equal(streamed);
    }

    [Fact]
    public void ThrowReportsUnmatchedTailEvenWhenOneInputIsExhausted()
    {
        var error = Assert.Throws<FormulaException>(() => Run("a + b", [P(0, 2), P(1, 3)], [P(0, 1)], MissingValuePolicy.Throw));
        error.Diagnostic.Should().Be(new FormulaDiagnostic("Missing series value.", 2, 1, P(1, 3).Timestamp.UtcDateTime));
    }

    [Fact]
    public void MissingValuesApplyAtEachSeriesNodeAndScalarsNeverGenerateTimestamps()
    {
        FormulaPoint[] a = [P(0, 0), P(1, 4)], b = [P(1, 2), P(2, 5)];
        const string expression = "(a + 10) - b";
        Run(expression, a, b).Should().Equal(P(1, 12));
        Run(expression, a, b, MissingValuePolicy.UnionWithZero).Should().Equal(P(0, 10), P(1, 12), P(2, -5));
        Run("a * (b + b)", a, b, MissingValuePolicy.UnionWithZero, "m2").Should().Equal(P(0, 0), P(1, 16), P(2, 0));
        Assert.Throws<FormulaException>(() => Run(expression, a, b, MissingValuePolicy.Throw))
            .Diagnostic.Should().Be(new FormulaDiagnostic("Missing series value.", 9, 1, _start));
        Assert.Throws<FormulaException>(() => Run("a / b", a, b, MissingValuePolicy.UnionWithZero, "ratio"))
            .Diagnostic.Should().Be(new FormulaDiagnostic("Division by zero.", 2, 1, _start));
        Run("a / b", a, b, MissingValuePolicy.Intersection, "ratio").Should().Equal(P(1, 2));
    }

    [Theory]
    [InlineData("sum", 9)]
    [InlineData("average", 3)]
    [InlineData("count", 3)]
    [InlineData("min", -1)]
    [InlineData("max", 10)]
    public void RollupsIgnoreMissingPointsAndOmitEmptyBuckets(string function, int expected)
    {
        var text = $"{function}(a, 1d)";
        var bound = _engine.Compile(text);
        (bound.OutputUnit, bound.OutputPeriod, bound.Alignment).Should().Be((function == "count" ? "count" : "m", Granularity.Day, "UTC"));
        Run(text, [P(1, 0), P(10, -1), P(23, 10), P(55, 7)])
            .Should().Equal(P(0, expected), P(48, function == "count" ? 1 : 7));
    }

    [Fact]
    public void OuterArithmeticOnlySeesCompletedBuckets()
    {
        FormulaPoint[] a = [P(0, 1), P(14, 3), P(72, 4)], b = [P(1, 9), P(24, 5)];
        const string expression = "sum(a,1d) + min(b,1d)";
        Run(expression, a, b).Should().Equal(P(0, 13));
        Run(expression, a, b, MissingValuePolicy.UnionWithZero).Should().Equal(P(0, 13), P(24, 5), P(72, 4));
        Assert.Throws<FormulaException>(() => Run(expression, a, b, MissingValuePolicy.Throw)).Diagnostic.At.Should().Be(P(24, 0).Timestamp.UtcDateTime);
        Run("sum(a + b, 1d)", a, b).Should().BeEmpty();
        Run("average(a + b, 1d)", a, b, MissingValuePolicy.UnionWithZero).Should().Equal(P(0, 13d / 3), P(24, 5), P(72, 4));
        Run("sum(average(a,1d),1w) + sum(b,1w)", a, b).Should().Equal(P(0, 20));
    }

    [Fact]
    public void CanonicalCalendarBucketsCoverMondayWeeksLeapDaysAndYearBoundaries()
    {
        FormulaPoint[] values = [P(-1, 1), P(0, 2), P(7 * 24 - 1, 4), P(7 * 24, 8)];
        Run("sum(a,1w)", values).Should().Equal(P(-7 * 24, 1), P(0, 6), P(7 * 24, 8));
        Run("sum(a,1mo)", [P(59 * 24 + 23, 1), P(60 * 24, 2)])
            .Should().Equal(P(31 * 24, 1), P(60 * 24, 2));
        Run("sum(sum(sum(sum(a,1mo),3mo),6mo),1y)", values)
            .Should().Equal(P(-365 * 24, 1), P(0, 14));
    }

    [Theory]
    [InlineData("sum(a,1h)")]
    [InlineData("sum(a,5m)")]
    [InlineData("sum(a,1D)")]
    [InlineData("SUM(a,1d)")]
    [InlineData("sum(a,2d)")]
    [InlineData("sum(a,1 d)")]
    [InlineData("sum(a,)")]
    [InlineData("sum(a,")]
    [InlineData("sum(a)")]
    [InlineData("average(4,1d)")]
    [InlineData("sum(a,1d,1y)")]
    [InlineData("sum(sum(a,1w),1mo)")]
    [InlineData("sum(sum(a,1w),1y)")]
    [InlineData("sum(a,1mo) + sum(b,1w)")]
    [InlineData("sum(a,1d) + count(b,1d)")]
    public void InvalidRollupsFailAtBindTime(string text)
    {
        var error = Assert.Throws<FormulaException>(() => _engine.Compile(text));
        error.Diagnostic.Start.Should().BeInRange(0, text.Length);
        error.Diagnostic.Length.Should().BeInRange(0, text.Length - error.Diagnostic.Start);
    }

    [Fact]
    public void RejectsIrregularInputsAndReportsOverflowAtTheContributingPoint()
    {
        var irregular = new SeriesDescriptor(_a.Id, "a", "A", "m", Granularity.NonStandard);
        Assert.Throws<FormulaException>(() => new FormulaEngine(new SeriesCatalog([irregular])).Compile("count(a, 1h)"));
        var diagnostic = Assert.Throws<FormulaException>(() =>
            Run("sum(a, 1d)", [P(0, double.MaxValue), P(8, double.MaxValue)])).Diagnostic;
        (diagnostic.At, diagnostic.Start, diagnostic.Length).Should().Be((P(8, 0).Timestamp.UtcDateTime, 0, 3));
    }
}
