using Chrono.TimeSeries.Named;
using Point = Chrono.TimeSeries.TimeSeriesPoint<double>;

namespace Chrono.TimeSeries.Formulas;

public sealed partial class FormulaEngine
{
    /// <summary>Compiles and evaluates an expression using the data in a double series catalog.</summary>
    public IReadOnlySparseTimeSeries<double> Evaluate(string expression, FormulaOptions? options = null,
        CancellationToken cancellationToken = default) =>
        Evaluate(Compile(expression, options), cancellationToken);

    /// <summary>Evaluates a compiled formula against this engine's in-memory catalog.</summary>
    public IReadOnlySparseTimeSeries<double> Evaluate(CompiledFormula formula, CancellationToken cancellationToken = default)
    {
        if (_catalog is not SeriesCatalog<double> memory)
            throw new InvalidOperationException("Provide a double series catalog, a data resolver or a streaming data source.");
        return Evaluate(formula, memory.GetData, cancellationToken);
    }

    /// <summary>Evaluates a formula using sparse points or the logical slots of bounded stepwise series.</summary>
    public static IReadOnlySparseTimeSeries<double> Evaluate(CompiledFormula formula,
        Func<Guid, IReadOnlyTimeSeries<double>> resolve, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(formula);
        ArgumentNullException.ThrowIfNull(resolve);
        cancellationToken.ThrowIfCancellationRequested();
        var inputs = formula.Dependencies.ToDictionary(id => id, id => Points(resolve(id)));
        var result = new SortedArrayTimeSeries<double>(formula.OutputPeriod);
        var evaluator = new FormulaEvaluator(formula.Tree, formula.MissingValuePolicy);
        foreach (var point in evaluator.Run(inputs, cancellationToken, final: true, inMemory: true))
            result.Set(point.Timestamp, point.Value);
        return result;
    }

    private static IEnumerable<Point> Points(IReadOnlyTimeSeries<double> series) => series switch
    {
        IReadOnlySparseTimeSeries<double> sparse => sparse.GetPoints(),
        IBoundedStepwiseTimeSeries<double> stepwise => LogicalPoints(stepwise),
        _ => throw new NotSupportedException("Provide ordered points for series without sparse or stepwise enumeration.")
    };

    private static IEnumerable<Point> LogicalPoints(IBoundedStepwiseTimeSeries<double> series)
    {
        var at = series.LogicalRangeStart;
        while (true)
        {
            yield return new Point(at, series[at]);
            if (at == series.LogicalRangeEnd)
                yield break;
            at = PeriodGrid.AddPeriods(at, series.Period);
        }
    }
}
