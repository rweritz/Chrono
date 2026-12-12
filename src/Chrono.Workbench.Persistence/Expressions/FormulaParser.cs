using System.Globalization;
using Parlot;
using Parlot.Fluent;

namespace Chrono.Workbench.Persistence;

// An iterative precedence parser over Parlot's scanner. Explicit stacks keep
// even thousands of unclosed parentheses or unary signs off the call stack.
internal sealed class FormulaParser(string text, IReadOnlyCollection<FormulaInput> series, string? outputUnit)
{
    private readonly Dictionary<string, FormulaInput> _names = series.ToDictionary(x => x.FormulaName, StringComparer.Ordinal);
    private readonly HashSet<Guid> _dependencies = [];
    private readonly List<Expression> _nodes = [];
    private readonly List<int> _offsets = [];
    private readonly Stack<Operator> _operators = new();
    private readonly Stack<Term> _terms = new();

    private readonly record struct Term(int Index, int Depth, FormulaInput? Shape);
    private readonly record struct Operator(char Symbol, int Offset, bool Unary = false)
    {
        public int Precedence => Unary ? 3 : Symbol switch { '(' => 0, '+' or '-' => 1, _ => 2 };
    }

    public (FormulaTree Tree, FormulaInput Output, Guid[] Dependencies) Parse()
    {
        var scanner = new Scanner(text);
        int tokens = 0;
        bool needOperand = true;
        while (true)
        {
            scanner.SkipWhiteSpaceOrNewLine();
            int start = scanner.Cursor.Offset;
            if (start == text.Length)
                break;
            if (++tokens > 2048)
                throw Error("Limit the expression to 2,048 tokens.", start);

            char c = scanner.Cursor.Current;
            if (needOperand)
            {
                if (scanner.ReadChar('(') || scanner.ReadChar('-') || scanner.ReadChar('+'))
                {
                    _operators.Push(new Operator(c, start, c != '('));
                    continue;
                }

                ReadOperand(scanner, start);
                needOperand = false;
            }
            else if (scanner.ReadChar(')'))
            {
                while (_operators.TryPeek(out var pending) && pending.Symbol != '(')
                    Reduce(_operators.Pop());
                if (!_operators.TryPop(out _))
                    throw Error("Unexpected closing parenthesis.", start);
            }
            else if (scanner.ReadChar('+') || scanner.ReadChar('-') || scanner.ReadChar('*') || scanner.ReadChar('/'))
            {
                var next = new Operator(c, start);
                while (_operators.TryPeek(out var pending) && pending.Precedence >= next.Precedence)
                    Reduce(_operators.Pop());
                _operators.Push(next);
                needOperand = true;
            }
            else
                throw Error("Expected an arithmetic operator or the end of the expression.", start);
        }

        if (needOperand)
            throw Error("Expected a series, number or parenthesized expression.", text.Length, 0);
        while (_operators.TryPop(out var op))
        {
            if (op.Symbol == '(')
                throw Error("Missing closing parenthesis.", op.Offset);
            Reduce(op);
        }

        var output = _terms.Pop().Shape
            ?? throw Error("The result must be a time series.", 0, text.Length);
        if (outputUnit != null && outputUnit != output.Unit)
            throw Error("The output unit must match the inferred series unit.", 0, text.Length);

        var tree = new FormulaTree(FormulaEngine.LanguageVersion, [.. _nodes], [.. _offsets]);
        return (tree, output, [.. _dependencies.Order()]);
    }

    private void ReadOperand(Scanner scanner, int start)
    {
        if (char.IsAsciiLetterLower(scanner.Cursor.Current))
        {
            scanner.ReadWhile(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '_', out var name);
            scanner.SkipWhiteSpaceOrNewLine();
            if (scanner.Cursor.Current == '(')
                throw Error("Unknown function.", start, name.Length);
            if (!_names.TryGetValue(name.ToString(), out var series))
                throw Error("Unknown formula name.", start, name.Length);
            if (_dependencies.Add(series.SeriesId) && _dependencies.Count > 100)
                throw Error("Limit the formula to 100 distinct series.", start, name.Length);
            Push(new Reference(series.SeriesId), start, series, 1);
            return;
        }

        const NumberOptions number = NumberOptions.AllowDecimalSeparator | NumberOptions.AllowExponent;
        if (!scanner.ReadDecimal(number, out var literal))
            throw Error("Expected a lowercase formula name, number or parenthesized expression.", start);
        if (!double.TryParse(literal, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
            || !double.IsFinite(value))
            throw Error("Use a finite number.", start, literal.Length);
        Push(new Literal(value), start, null, 1);
    }

    private void Reduce(Operator op)
    {
        var right = _terms.Pop();
        if (op.Unary)
        {
            Push(new Unary(op.Symbol, right.Index), op.Offset, right.Shape, right.Depth + 1);
            return;
        }

        var left = _terms.Pop();
        var shape = ResolveShape(left.Shape, right.Shape, op);
        Push(new Binary(op.Symbol, left.Index, right.Index), op.Offset, shape, Math.Max(left.Depth, right.Depth) + 1);
    }

    private FormulaInput? ResolveShape(FormulaInput? left, FormulaInput? right, Operator op)
    {
        if (right == null)
            return left;
        if (left == null)
        {
            if (op.Symbol is '-' or '/')
                throw Error("A scalar cannot subtract or divide a series.", op.Offset);
            return right;
        }
        if (left.Period != right.Period || left.Alignment != right.Alignment)
            throw Error("Series must have the same period and alignment.", op.Offset);
        if (op.Symbol is '+' or '-')
        {
            if (left.Unit != right.Unit)
                throw Error("Addition and subtraction require identical units.", op.Offset);
            return left;
        }
        if (outputUnit == null)
            throw Error("Supply an output unit when multiplying or dividing two series.", op.Offset);
        return left with { Unit = outputUnit };
    }

    private void Push(Expression node, int start, FormulaInput? shape, int depth)
    {
        if (depth > 64)
            throw Error("Limit the expression tree to 64 levels.", start);
        _terms.Push(new Term(_nodes.Count, depth, shape));
        _nodes.Add(node);
        _offsets.Add(start);
    }

    private static FormulaException Error(string message, int start, int length = 1) =>
        new(new FormulaDiagnostic(message, start, length));
}
