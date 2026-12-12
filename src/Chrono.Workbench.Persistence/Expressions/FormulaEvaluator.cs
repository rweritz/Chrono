namespace Chrono.Workbench.Persistence;

internal static class FormulaEvaluator
{
    // Bounded by expression size and the number of input streams, independent
    // of their lengths. Repeated references share one ordered cursor.
    public static IEnumerable<FormulaPoint> Run(FormulaTree tree,
        IReadOnlyDictionary<Guid, IEnumerable<FormulaPoint>> inputs, CancellationToken token)
    {
        long remainingNodeVisits = 1_000_000_000;
        var cursors = new Dictionary<Guid, Cursor>();
        var values = new double?[tree.Nodes.Length];
        try
        {
            foreach (var reference in tree.Nodes.OfType<Reference>())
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
                    if (cursor.Point is { } point && (next == null || point.At < next))
                        next = point.At;
                }
                if (next is not DateTime at)
                    yield break;

                remainingNodeVisits -= tree.Nodes.Length;
                if (remainingNodeVisits < 0)
                    throw new FormulaException(new("The calculation exceeded its execution budget.", 0, 0, at));

                for (int i = 0; i < tree.Nodes.Length; i++)
                {
                    values[i] = tree.Nodes[i] switch
                    {
                        Literal literal => literal.Value,
                        Reference reference => cursors[reference.SeriesId].ValueAt(at),
                        Unary unary => unary.Operator == '-' ? -values[unary.Operand] : values[unary.Operand],
                        Binary binary => Compute(binary.Operator, values[binary.Left], values[binary.Right],
                            tree.Offsets[i], at),
                        _ => throw new InvalidOperationException()
                    };
                }

                if (values[^1] is double result)
                    yield return new FormulaPoint(at, result == 0 ? 0 : result);

                token.ThrowIfCancellationRequested();
                foreach (var cursor in cursors.Values)
                {
                    if (cursor.Point?.At == at)
                        cursor.Advance();
                }
            }
        }
        finally
        {
            foreach (var cursor in cursors.Values)
                cursor.Dispose();
        }
    }

    private static double? Compute(char op, double? left, double? right, int offset, DateTime at)
    {
        // Intersection is local to each binary node. In particular a missing
        // numerator suppresses a division, while a present zero does not.
        if (left is not double a || right is not double b)
            return null;
        double result = op switch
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

    private sealed class Cursor(IEnumerator<FormulaPoint> source) : IDisposable
    {
        public FormulaPoint? Point { get; private set; }

        public void Advance() => Point = source.MoveNext() ? source.Current : null;

        public double? ValueAt(DateTime at) => Point is { } point && point.At == at ? point.Value : null;

        public void Dispose() => source.Dispose();
    }
}
