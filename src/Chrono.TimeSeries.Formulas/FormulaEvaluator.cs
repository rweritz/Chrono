using Point = Chrono.TimeSeries.TimeSeriesPoint<double>;
using Series = Chrono.TimeSeries.SortedArrayTimeSeries<double>;

namespace Chrono.TimeSeries.Formulas;

// A roll-up cuts the tree into expressions running at different cadences. A
// frame consumes either individual raw timestamps or completed child buckets.
// Children precede their parents so a boundary closes inside out, even at EOF.
internal sealed class FormulaEvaluator
{
    private const int BatchSize = 4096;

    private sealed class Frame(RollupAccumulator? destination)
    {
        public readonly List<int> Nodes = [];
        public readonly RollupAccumulator? Destination = destination;
        public Period? Period;
        public DateTime? At;
        public Series? Results;
        public int Position;
    }

    private readonly FormulaTree _tree;
    private readonly MissingValuePolicy _policy;
    private readonly FormulaBatch _batch;
    private readonly Dictionary<Guid, Cursor> _inputs = [];
    private readonly Cursor[] _cursors;
    private readonly DateTime[] _times = new DateTime[BatchSize];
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
        _cursors = _inputs.Values.ToArray();
        _batch = new FormulaBatch(tree, _policy, _series,
            _inputs.ToDictionary(p => p.Key, p => p.Value.Column),
            _frames.Where(f => f.Period == null).Select(f => f.Nodes));
    }

    private void Compile(int index, Frame frame)
    {
        switch (_tree.Nodes[index])
        {
            case Reference reference:
                if (!_inputs.ContainsKey(reference.SeriesId))
                    _inputs.Add(reference.SeriesId, new Cursor());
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

    public IEnumerable<Point> Run(IReadOnlyDictionary<Guid, IEnumerable<Point>> inputs,
        CancellationToken token, bool final = false, bool inMemory = false)
    {
        try
        {
            // Database pages and arrays are already buffered. Never read ahead
            // on a lazy source, even if a formula references it more than once.
            int capacity = _times.Length;
            foreach (var (id, cursor) in _inputs)
            {
                token.ThrowIfCancellationRequested();
                if (!inMemory && inputs[id] is not (List<Point> or Point[]))
                    capacity = 1;
                cursor.Open(inputs[id]);
            }

            int count;
            while ((count = ReadBatch(capacity, token)) != 0)
            {
                foreach (var frame in _frames)
                {
                    frame.Position = 0;
                    frame.Results = frame.Period == null && capacity > 1
                        ? _batch.Evaluate(frame.Nodes, token) : null;
                }

                for (int row = 0; row < count; row++)
                {
                    token.ThrowIfCancellationRequested();
                    DateTime at = _times[row];
                    if (_frames.Count > 1 && CloseBefore(at) is { } closed)
                    {
                        yield return closed;
                        token.ThrowIfCancellationRequested();
                    }
                    foreach (var frame in _frames)
                        if (frame.At == null && Feed(frame, at) is { } result)
                            yield return result;
                }
            }

            if (final && Finish() is { } last)
                yield return last;
        }
        finally
        {
            foreach (var cursor in _cursors)
                cursor.Dispose();
        }
    }

    private int ReadBatch(int capacity, CancellationToken token)
    {
        foreach (var cursor in _cursors)
            cursor.ResetBatch();
        int count = 0;
        while (count < capacity)
        {
            token.ThrowIfCancellationRequested();
            DateTime? next = null;
            foreach (var cursor in _cursors)
            {
                if (cursor.Peek() is not { } point)
                    continue;
                if (!double.IsFinite(point.Value))
                {
                    if (count != 0)
                        return count;
                    throw new FormulaException(new("Non-finite input value.", 0, 0, point.Timestamp.UtcDateTime));
                }
                if (next == null || point.Timestamp.UtcDateTime < next)
                    next = point.Timestamp.UtcDateTime;
            }
            if (next is not DateTime at)
                break;
            if (count != 0 && at <= _times[count - 1])
                break;

            if (_remaining < _tree.Nodes.Length)
            {
                if (count != 0)
                    return count;
                throw new FormulaException(new("The calculation exceeded its execution budget.", 0, 0, at));
            }
            _remaining -= _tree.Nodes.Length;
            _times[count++] = at;
            foreach (var cursor in _cursors)
                cursor.Buffer(at);
        }
        return count;
    }

    private Point? Feed(Frame frame, DateTime at)
    {
        if (frame.Results is { } results)
        {
            int i = frame.Position;
            if (i == results.ExplicitPointCount || results.TickKeys[i] != at.Ticks)
                return null;
            frame.Position++;
            return Emit(frame, at, results.Values[i]);
        }

        // Completed buckets, lazy inputs and diagnostic replay are evaluated
        // in order. A reference paired with a roll-up is read at bucket start.
        foreach (int i in frame.Nodes)
            if (_tree.Nodes[i] is Reference reference)
                _values[i] = _inputs[reference.SeriesId].ValueAt(at);

        if (frame.Period is not { } period)
            return Calculate(frame, at);
        frame.At = PeriodGrid.FloorToBucket(at, period).UtcDateTime;
        return null;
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

        return _values[frame.Nodes[^1]] is double result ? Emit(frame, at, result) : null;
    }

    private static Point? Emit(Frame frame, DateTime at, double result)
    {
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
        if (binary.Operator == '/' && b == 0)
            throw new FormulaException(new("Division by zero.", offset, 1, at));
        double result = FormulaBatch.Scalar(binary.Operator, a, b);
        if (!double.IsFinite(result))
            throw new FormulaException(new("Arithmetic produced a non-finite value.", offset, 1, at));
        return result;
    }

    private sealed class Cursor : IDisposable
    {
        // Bind already checked the grid. Batch keys are exact UTC ticks, including
        // irregular timestamps, and are never rounded to a storage period.
        public readonly Series Column = new(Period.NonStandard);
        private IEnumerator<Point>? _source;
        private Point? _point;
        private bool _advance;
        private int _position;

        public void Open(IEnumerable<Point> source)
        {
            _source = source.GetEnumerator();
            _advance = true;
        }

        public Point? Peek()
        {
            if (_advance)
            {
                _point = _source!.MoveNext() ? _source.Current : null;
                _advance = false;
            }
            return _point;
        }

        public void ResetBatch()
        {
            Column.Clear();
            _position = 0;
        }

        public void Buffer(DateTime at)
        {
            if (_point is { } point && point.Timestamp.UtcDateTime == at)
            {
                Column.Set(point.Timestamp, point.Value);
                _advance = true;
            }
        }

        public double? ValueAt(DateTime at)
        {
            var ticks = Column.TickKeys;
            while (_position < ticks.Length && ticks[_position] < at.Ticks)
                _position++;
            return _position < ticks.Length && ticks[_position] == at.Ticks ? Column.Values[_position] : null;
        }

        public void Dispose()
        {
            _source?.Dispose();
            _source = null;
        }
    }
}
