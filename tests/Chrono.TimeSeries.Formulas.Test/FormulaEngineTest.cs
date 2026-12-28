using Chrono.TimeSeries.Named;
using FormulaPoint = Chrono.TimeSeries.TimeSeriesPoint<double>;
using FluentAssertions;
using Xunit;

namespace Chrono.TimeSeries.Formulas.Test;

public sealed class FormulaEngineTest
{
    private static readonly SeriesDescriptor _load = new(Guid.NewGuid(), "load_1", "Load", "kW", Granularity.Hour);
    private static readonly SeriesDescriptor _solar = new(Guid.NewGuid(), "solar", "Solar", "kW", Granularity.Hour);

    private static readonly FormulaEngine _engine = new(new SeriesCatalog([_load, _solar]));

    private static CompiledFormula Bind(string text, string? unit = null) =>
        _engine.Compile(text, new FormulaOptions(OutputUnit: unit));

    private static FormulaPoint Point(int hour, double value) => new(DateTime.UnixEpoch.AddHours(hour), value);

    private static IEnumerable<FormulaPoint> Evaluate(CompiledFormula formula, IEnumerable<FormulaPoint> load,
        IEnumerable<FormulaPoint>? solar = null, CancellationToken token = default) =>
        FormulaEngine.Evaluate(formula, new Dictionary<Guid, IEnumerable<FormulaPoint>>
        {
            [_load.Id] = load,
            [_solar.Id] = solar ?? []
        }, token);

    [Theory]
    [InlineData("load_1 - 2 * 3", 6)]
    [InlineData("(load_1 - 2) * 3", 30)]
    [InlineData("load_1 / 2 / 3", 2)]
    [InlineData("load_1 - 3 - 1", 8)]
    [InlineData("1.5e+1 + -(+load_1)", 3)]
    [InlineData("(2 + 3) * load_1 / (4 - 2)", 30)]
    [InlineData("load_1 * .5", 6)]
    [InlineData("--load_1 * -2.5e-1", -3)]
    public void EvaluatesScalarAndSeriesArithmeticInOrder(string expression, double expected)
    {
        var formula = Bind(expression);
        formula.OutputUnit.Should().Be("kW");
        Evaluate(formula, [Point(0, 12)]).Should().Equal(Point(0, expected));
    }

    [Fact]
    public void BatchFaultsPreserveValidPrefixAndReportFirstTimestampBeforeOperatorOrder()
    {
        // Left subtree overflows at hour 2, right subtree divides by zero at hour 1.
        const string text = "load_1 * 2 + load_1 / solar";
        using var points = Evaluate(Bind(text, "kW"),
            [Point(0, 3), Point(1, 4), Point(2, double.MaxValue), Point(3, double.NaN)],
            [Point(0, 1), Point(1, 0), Point(2, 2)]).GetEnumerator();

        points.MoveNext().Should().BeTrue();
        points.Current.Should().Be(Point(0, 9));
        Assert.Throws<FormulaException>(() => points.MoveNext()).Diagnostic.Should().Be(
            new FormulaDiagnostic("Division by zero.", text.IndexOf('/'), 1, Point(1, 0).Timestamp.UtcDateTime));
    }

    [Fact]
    public void NonFiniteIntermediateIsReportedEvenIfIntersectionWouldDiscardIt()
    {
        const string text = "load_1 * 2 + solar";
        var points = Evaluate(Bind(text), [Point(0, 1), Point(1, double.MaxValue)], [Point(0, 2)]);
        Assert.Throws<FormulaException>(() => points.ToArray()).Diagnostic.Should().Be(
            new FormulaDiagnostic("Arithmetic produced a non-finite value.", text.IndexOf('*'), 1, Point(1, 0).Timestamp.UtcDateTime));
    }

    [Fact]
    public void IntersectionDistinguishesZeroFromAbsenceAndSkipsMissingDivisions()
    {
        var formula = Bind("(load_1 / solar) + 1", "ratio");
        formula.OutputUnit.Should().Be("ratio");
        Evaluate(formula, [Point(0, 5), Point(2, 0), Point(4, 8)],
                [Point(1, 0), Point(2, 2), Point(3, 0), Point(4, 2)])
            .Should().Equal(Point(2, 1), Point(4, 5));
        Evaluate(formula, [Point(0, 5)], []).Should().BeEmpty();
    }

    [Fact]
    public void CanonicalIdentityIgnoresPresentationButRetainsStructureDependenciesAndContract()
    {
        var formula = Bind("load_1 + solar * 0");
        formula.Dependencies.Should().BeEquivalentTo([_load.Id, _solar.Id]);
        formula.CanonicalJson.Should().Contain(_solar.Id.ToString()).And.NotContain("solar");
        formula.Hash.Should().Equal(Bind("  (load_1)\n+ (solar*0.0e3) ", "kW").Hash);
        formula.Hash.Should().NotEqual(Bind("load_1").Hash);
        formula.Hash.Should().NotEqual(Bind("solar * 0 + load_1").Hash);
        var replacement = new SeriesDescriptor(Guid.NewGuid(), "solar", "Solar", "kW", Granularity.Hour);
        var engine = new FormulaEngine(new SeriesCatalog([_load, replacement]));
        formula.Hash.Should().NotEqual(engine.Compile("load_1 + solar * 0").Hash);
        Bind("load_1 * solar", "a").Hash.Should().NotEqual(Bind("load_1 * solar", "b").Hash);
    }

    [Theory]
    [InlineData("load_1 + unknown", 9, 7)]
    [InlineData("load_1 + ", 9, 0)]
    [InlineData("load_1 + * 1", 9, 1)]
    [InlineData("(load_1", 0, 1)]
    [InlineData("load_1)", 6, 1)]
    [InlineData("load_1 solar", 7, 1)]
    [InlineData("load_1 + 1e999", 9, 5)]
    [InlineData("resample(load_1, 1h)", 0, 8)]
    [InlineData("5 / solar", 2, 1)]
    [InlineData("4 - solar", 2, 1)]
    [InlineData("load_1 * solar", 7, 1)]
    [InlineData("load_1 / solar", 7, 1)]
    public void ReportsSourceSpanBeforeSaving(string expression, int start, int length)
    {
        var error = Assert.Throws<FormulaException>(() => Bind(expression)).Diagnostic;
        (error.Start, error.Length).Should().Be((start, length));
        error.At.Should().BeNull();
    }

    [Theory]
    [InlineData("")]
    [InlineData("=load_1")]
    [InlineData("load_1 + 1e")]
    [InlineData("load_1 + 1,000")]
    [InlineData("load_1 + NaN")]
    [InlineData("load_1 + 'text'")]
    [InlineData("load_1 // comment")]
    [InlineData("load_1 /*comment*/")]
    [InlineData("load_1[0]")]
    [InlineData("load_1.value")]
    [InlineData("load_1\0")]
    [InlineData("load_1 > 0")]
    [InlineData("load_1 = 1")]
    [InlineData("LOAD_1")]
    [InlineData("1 + 2")]
    public void RejectsExpressionsOutsideTheLanguage(string expression) =>
        Assert.Throws<FormulaException>(() => Bind(expression));

    [Fact]
    public void ValidatesEachSeriesOperationAndIntendedOutput()
    {
        foreach (var other in new[]
        {
            new SeriesDescriptor(_solar.Id, "solar", "Solar", "MW", Granularity.Hour),
            new SeriesDescriptor(_solar.Id, "solar", "Solar", "kW", Granularity.Day),
            new SeriesDescriptor(_solar.Id, "solar", "Solar", "kW", Granularity.NonStandard)
        })
        {
            var error = Assert.Throws<FormulaException>(() =>
                new FormulaEngine(new SeriesCatalog([_load, other])).Compile("(load_1 - solar) * 2")).Diagnostic;
            error.Start.Should().Be(8);
        }
        Assert.Throws<FormulaException>(() => Bind("load_1 + solar", "MW"));
        Assert.Throws<FormulaException>(() => Bind("load_1 * solar", new string('u', 65)));
        Assert.Throws<FormulaException>(() => _engine.Compile("load_1", new FormulaOptions((MissingValuePolicy)42)));
    }

    [Fact]
    public void EnforcesByteTokenAndTreeLimitsIndependently()
    {
        string maximumText = "solar".PadLeft(16384);
        Bind(maximumText);
        Assert.Throws<FormulaException>(() => Bind(maximumText + " "));
        string maximumTokens = new string('(', 1023) + "+solar" + new string(')', 1023);
        Bind(maximumTokens);
        Assert.Throws<FormulaException>(() => Bind("+" + maximumTokens)).Message.Should().Contain("tokens");
        Bind(new string('-', 63) + "solar");
        Assert.Throws<FormulaException>(() => Bind(new string('-', 64) + "solar"));
        Assert.Throws<FormulaException>(() => Bind("solar" + string.Concat(Enumerable.Repeat("+1", 64))));
    }

    [Fact]
    public void AllowsOneHundredDistinctSeriesInABalancedExpression()
    {
        var series = Enumerable.Range(0, 101).Select(i =>
            new SeriesDescriptor(Guid.NewGuid(), $"load_{i}", "Load", "kW", Granularity.Hour)).ToArray();
        var engine = new FormulaEngine(new SeriesCatalog(series));
        string expression = string.Join("+", series.Take(100).Chunk(10)
            .Select(chunk => "(" + string.Join("+", chunk.Select(x => x.Name)) + ")"));
        engine.Compile(expression + "+load_0").Dependencies.Should().HaveCount(100);
        Assert.Throws<FormulaException>(() => engine.Compile(expression + "+load_100"))
            .Message.Should().Contain("100 distinct");
    }

    [Fact]
    public void ReportsFirstRuntimeFailureIncludingTimestampAndOperator()
    {
        var result = Evaluate(Bind("load_1 / solar", "ratio"),
            [Point(1, 7), Point(2, 2), Point(3, 1)], [Point(1, 7), Point(2, 0), Point(3, 0)]);
        Assert.Throws<FormulaException>(() => result.ToArray()).Diagnostic.Should().Be(
            new FormulaDiagnostic("Division by zero.", 7, 1, Point(2, 0).Timestamp.UtcDateTime));
        var overflow = Evaluate(Bind("load_1 * 2"), [Point(1, double.MaxValue)]);
        Assert.Throws<FormulaException>(() => overflow.ToArray()).Diagnostic.At.Should().Be(Point(1, 0).Timestamp.UtcDateTime);
        double zero = Evaluate(Bind("-load_1 / 2"), [Point(0, double.Epsilon)]).Single().Value;
        BitConverter.DoubleToInt64Bits(zero).Should().Be(0);
    }

    [Fact]
    public void PreservesIrregularInstantsAndReportsNonFiniteInputsInUtc()
    {
        var irregular = new SeriesDescriptor(_load.Id, "load_1", "Load", "kW", Granularity.NonStandard);
        var formula = new FormulaEngine(new SeriesCatalog([irregular])).Compile("load_1 + 1");
        (formula.OutputPeriod, formula.Alignment).Should().Be((Granularity.NonStandard, "Unrestricted"));

        var time = DateTimeOffset.UnixEpoch.AddTicks(3).ToOffset(TimeSpan.FromHours(5));
        var result = Evaluate(formula, [new(time, 3)]).Single();
        result.Timestamp.Offset.Should().Be(TimeSpan.Zero);
        result.Should().Be(new FormulaPoint(time, 4));
        var invalid = Evaluate(formula, [new(time, double.NaN)]);
        Assert.Throws<FormulaException>(() => invalid.ToArray()).Diagnostic.Should().Be(
            new FormulaDiagnostic("Non-finite input value.", 0, 0, time.UtcDateTime));
    }

    [Fact]
    public void RepeatedReferencesStreamOnceAndCancellationClosesTheInput()
    {
        int opened = 0;
        int closed = 0;
        IEnumerable<FormulaPoint> Read()
        {
            opened++;
            try
            {
                yield return Point(0, 3);
                throw new InvalidOperationException("The next page should not be read.");
            }
            finally
            {
                closed++;
            }
        }

        using var source = new CancellationTokenSource();
        using var result = Evaluate(Bind("load_1 + load_1"), Read(), token: source.Token).GetEnumerator();
        result.MoveNext().Should().BeTrue();
        result.Current.Should().Be(Point(0, 6));
        source.Cancel();
        Assert.Throws<OperationCanceledException>(() => result.MoveNext());
        opened.Should().Be(1);
        closed.Should().Be(1);
    }
}
