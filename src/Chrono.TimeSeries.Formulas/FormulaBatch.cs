using Series = Chrono.TimeSeries.SortedArrayTimeSeries<double>;

namespace Chrono.TimeSeries.Formulas;

// Raw frames operate on sparse columns. The parser emits a postorder tree,
// so a temporary can be reused as soon as its parent has consumed it.
internal sealed class FormulaBatch
{
    private readonly Series?[] _columns;
    private readonly double[] _scalars;
    private readonly FormulaTree _tree;
    private readonly MissingValuePolicy _policy;

    public FormulaBatch(FormulaTree tree, MissingValuePolicy policy, bool[] series,
        IReadOnlyDictionary<Guid, Series> inputs, IEnumerable<List<int>> frames)
    {
        _tree = tree;
        _policy = policy;
        _columns = new Series?[tree.Nodes.Length];
        _scalars = new double[tree.Nodes.Length];
        var available = new Stack<Series>();

        void Release(int index)
        {
            if (_columns[index] is { } column && tree.Nodes[index] is not Reference)
                available.Push(column);
        }

        foreach (var nodes in frames)
        {
            foreach (int i in nodes)
            {
                if (tree.Nodes[i] is Reference reference)
                    _columns[i] = inputs[reference.SeriesId];
                else if (tree.Nodes[i] is Literal literal)
                    _scalars[i] = literal.Value;
                else if (series[i])
                {
                    _columns[i] = available.TryPop(out var column) ? column : new Series(Period.NonStandard, 0);
                    if (tree.Nodes[i] is Unary unary)
                        Release(unary.Operand);
                    else if (tree.Nodes[i] is Binary binary)
                    {
                        Release(binary.Left);
                        Release(binary.Right);
                    }
                }
            }
        }
    }

    // Replay a faulty frame in timestamp order. This preserves the first failing
    // operator and any valid prefix, even when two subtrees fail on different rows.
    public Series? Evaluate(List<int> nodes, CancellationToken token)
    {
        foreach (int i in nodes)
        {
            token.ThrowIfCancellationRequested();
            switch (_tree.Nodes[i])
            {
                case Unary unary:
                    if (_columns[unary.Operand] is { } operand)
                        TimeSeriesMath.Multiply(operand, unary.Operator == '-' ? -1d : 1d, _columns[i]);
                    else
                        _scalars[i] = unary.Operator == '-' ? -_scalars[unary.Operand] : _scalars[unary.Operand];
                    break;
                case Binary binary:
                    if (_columns[i] is { } result)
                    {
                        if (!Calculate(binary, result))
                            return null;
                    }
                    else
                    {
                        _scalars[i] = Scalar(binary.Operator, _scalars[binary.Left], _scalars[binary.Right]);
                        if (!double.IsFinite(_scalars[i]))
                            return null;
                    }
                    break;
            }
        }
        return _columns[nodes[^1]];
    }

    private bool Calculate(Binary binary, Series output)
    {
        var left = _columns[binary.Left];
        var right = _columns[binary.Right];
        if (left != null && right != null)
        {
            // Include unmatched tails and let replay locate the first missing value.
            if (_policy == MissingValuePolicy.Throw && !left.TickKeys.SequenceEqual(right.TickKeys))
                return false;
            _ = binary.Operator switch
            {
                '+' => TimeSeriesMath.Add(left, right, _policy, output),
                '-' => TimeSeriesMath.Subtract(left, right, _policy, output),
                '*' => TimeSeriesMath.Multiply(left, right, _policy, output),
                '/' => TimeSeriesMath.Divide(left, right, _policy, output),
                _ => throw new InvalidOperationException()
            };
        }
        else
        {
            // The binder only permits a scalar on the left for + and *.
            var series = left ?? right!;
            double scalar = _scalars[left == null ? binary.Left : binary.Right];
            _ = binary.Operator switch
            {
                '+' => TimeSeriesMath.Add(series, scalar, output),
                '-' => TimeSeriesMath.Add(series, -scalar, output),
                '*' => TimeSeriesMath.Multiply(series, scalar, output),
                '/' => TimeSeriesMath.Divide(series, scalar, output),
                _ => throw new InvalidOperationException()
            };
        }

        foreach (double value in output.Values)
            if (!double.IsFinite(value))
                return false;
        return true;
    }

    public static double Scalar(char op, double left, double right) => op switch
    {
        '+' => left + right,
        '-' => left - right,
        '*' => left * right,
        '/' => left / right,
        _ => throw new InvalidOperationException()
    };
}
