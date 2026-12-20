using Point = Chrono.TimeSeries.TimeSeriesPoint<double>;

namespace Chrono.TimeSeries.Formulas;

// A roll-up cuts the tree into expressions running at different cadences. A
// frame consumes either individual raw timestamps or completed child buckets.
// Children precede their parents so a boundary closes inside out, even at EOF.
internal sealed class FormulaEvaluator
{
    private sealed class Frame(RollupAccumulator? destination)
    {
        public readonly List<int> Nodes = [];
        public readonly RollupAccumulator? Destination = destination;
        public Period? Period;
        public DateTime? At;
    }

    private readonly FormulaTree _tree;
    private readonly MissingValuePolicy _policy;
    private readonly List<Frame> _frames = [];
    private readonly double?[] _values;
    private readonly bool[] _series;
    private readonly RollupAccumulator?[] _buckets;
    private long _remaining = 1_000_000_000;

    public FormulaEvaluator(FormulaTree tree, MissingValuePolicy policy)
    {
        _tree = tree;
        _policy = policy;
        _values = new double?[tree.Nodes.Length];
        _series = new bool[tree.Nodes.Length];
        _buckets = new RollupAccumulator?[tree.Nodes.Length];
        var root = new Frame(null);
        Compile(tree.Nodes.Length - 1, root);
        _frames.Add(root);
    }

    private void Compile(int index, Frame frame)
    {
        switch (_tree.Nodes[index])
        {
            case Reference:
                _series[index] = true;
                break;
            case Unary unary:
                Compile(unary.Operand, frame);
                _series[index] = _series[unary.Operand];
                break;
            case Binary binary:
                Compile(binary.Left, frame);
                Compile(binary.Right, frame);
                _series[index] = _series[binary.Left] || _series[binary.Right];
                break;
            case Rollup rollup:
                var bucket = new RollupAccumulator(rollup.Function, _tree.Offsets[index]);
                var child = new Frame(bucket);
                Compile(rollup.Operand, child);
                _frames.Add(child);
                _buckets[index] = bucket;
                _series[index] = true;
                frame.Period = rollup.Target;
                break;
        }
        frame.Nodes.Add(index);
    }

    // Repeated references share one ordered cursor. Only unfinished buckets
    // survive the end of an input batch, regardless of the total point count.
    public IEnumerable<Point> Run(IReadOnlyDictionary<Guid, IEnumerable<Point>> inputs,
        CancellationToken token, bool final = false)
    {
        var cursors = new Dictionary<Guid, Cursor>();
        try
        {
            foreach (var reference in _tree.Nodes.OfType<Reference>())
            {
                if (cursors.ContainsKey(reference.SeriesId))
                    continue;
                token.ThrowIfCancellationRequested();
                var cursor = new Cursor(inputs[reference.SeriesId].GetEnumerator());
                cursors.Add(reference.SeriesId, cursor);
                cursor.Advance();
            }

            while (true)
            {
                token.ThrowIfCancellationRequested();
                DateTime? next = null;
                foreach (var cursor in cursors.Values)
                {
                    if (cursor.Point is { } point && (next == null || point.Timestamp.UtcDateTime < next))
                        next = point.Timestamp.UtcDateTime;
                }
                if (next is not DateTime at)
                    break;

                _remaining -= _tree.Nodes.Length;
                if (_remaining < 0)
                    throw new FormulaException(new("The calculation exceeded its execution budget.", 0, 0, at));

                // Close all old buckets before feeding any new timestamp.
                if (_frames.Count > 1 && CloseBefore(at) is { } closed)
                {
                    yield return closed;
                    token.ThrowIfCancellationRequested();
                }

                foreach (var frame in _frames)
                {
                    if (frame.At != null)
                        continue;

                    // A plain reference alongside a roll-up is aligned to the
                    // same bucket start. It can only occur on this first row.
                    foreach (int i in frame.Nodes)
                        if (_tree.Nodes[i] is Reference reference)
                            _values[i] = cursors[reference.SeriesId].ValueAt(at);

                    if (frame.Period is { } period)
                        frame.At = PeriodGrid.FloorToBucket(at, period).UtcDateTime;
                    else if (Calculate(frame, at) is { } result)
                        yield return result;
                }

                token.ThrowIfCancellationRequested();
                foreach (var cursor in cursors.Values)
                {
                    if (cursor.Point?.Timestamp.UtcDateTime == at)
                        cursor.Advance();
                }
            }

            if (final && Finish() is { } last)
                yield return last;
        }
        finally
        {
            foreach (var cursor in cursors.Values)
                cursor.Dispose();
        }
    }

    public Point? Finish() => CloseBefore(null);

    private Point? CloseBefore(DateTime? next)
    {
        foreach (var frame in _frames)
        {
            if (frame.At is not DateTime at || (next.HasValue &&
                PeriodGrid.FloorToBucket(next.Value, frame.Period!.Value).UtcDateTime == at))
                continue;
            frame.At = null;
            if (Calculate(frame, at) is { } result)
                return result;
        }
        return null;
    }

    private Point? Calculate(Frame frame, DateTime at)
    {
        foreach (int i in frame.Nodes)
        {
            _values[i] = _tree.Nodes[i] switch
            {
                Literal literal => literal.Value,
                Reference => _values[i],
                Unary unary => unary.Operator == '-' ? -_values[unary.Operand] : _values[unary.Operand],
                Binary binary => Compute(binary, _tree.Offsets[i], at),
                Rollup => _buckets[i]!.Finish(),
                _ => throw new InvalidOperationException()
            };
        }

        if (_values[frame.Nodes[^1]] is not double result)
            return null;
        if (frame.Destination == null)
            return new Point(at, result == 0 ? 0 : result);
        frame.Destination.Add(result, at);
        return null;
    }

    private double? Compute(Binary binary, int offset, DateTime at)
    {
        double? left = _values[binary.Left], right = _values[binary.Right];
        if (!left.HasValue || !right.HasValue)
        {
            // Neither two absent operands nor a scalar can create a timestamp.
            if (left == right || !_series[binary.Left] || !_series[binary.Right] ||
                _policy == MissingValuePolicy.Intersection)
                return null;
            if (_policy == MissingValuePolicy.Throw)
                throw new FormulaException(new("Missing series value.", offset, 1, at));
        }

        double a = left ?? 0, b = right ?? 0;
        double result = binary.Operator switch
        {
            '+' => a + b,
            '-' => a - b,
            '*' => a * b,
            '/' when b == 0 => throw new FormulaException(new("Division by zero.", offset, 1, at)),
            '/' => a / b,
            _ => throw new InvalidOperationException()
        };
        if (!double.IsFinite(result))
            throw new FormulaException(new("Arithmetic produced a non-finite value.", offset, 1, at));
        return result;
    }

    private sealed class Cursor(IEnumerator<Point> source) : IDisposable
    {
        public Point? Point { get; private set; }

        public void Advance()
        {
            Point = source.MoveNext() ? source.Current : null;
            if (Point is { } point && !double.IsFinite(point.Value))
                throw new FormulaException(new("Non-finite input value.", 0, 0, point.Timestamp.UtcDateTime));
        }

        public double? ValueAt(DateTime at) => Point is { } point && point.Timestamp.UtcDateTime == at ? point.Value : null;

        public void Dispose() => source.Dispose();
    }
}
