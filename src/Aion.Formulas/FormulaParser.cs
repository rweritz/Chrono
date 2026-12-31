using System.Globalization;
using Parlot;
using Parlot.Fluent;

namespace Aion.Formulas;

internal sealed record FormulaShape(string Unit, Granularity Granularity, string Alignment);

// An iterative precedence parser over Parlot's scanner. Explicit stacks keep
// even thousands of unclosed parentheses or unary signs off the call stack.
internal sealed class FormulaParser(string text, Func<string, FormulaBinding?> resolve, string? outputUnit, bool checkUnits)
{
    private readonly Dictionary<Guid, Granularity> _dependencies = [];
    private readonly List<Expression> _nodes = [];
    private readonly List<int> _offsets = [];
    private readonly Stack<Operator> _operators = new();
    private readonly Stack<Term> _terms = new();
    private int _tokens;

    private readonly record struct Term(int Index, int Depth, FormulaShape? Shape);
    private readonly record struct Operator(char Symbol, int Offset, bool Unary = false, string? Function = null)
    {
        public int Precedence => Unary ? 3 : Symbol switch { '(' => 0, '+' or '-' => 1, _ => 2 };
    }

    public (FormulaTree Tree, FormulaShape Output, IReadOnlyDictionary<Guid, Granularity> Dependencies) Parse()
    {
        var scanner = new Scanner(text);
        bool needOperand = true;
        while (true)
        {
            scanner.SkipWhiteSpaceOrNewLine();
            int start = scanner.Cursor.Offset;
            if (start == text.Length)
                break;
            Token(start);

            char c = scanner.Cursor.Current;
            if (needOperand)
            {
                if (scanner.ReadChar('(') || scanner.ReadChar('-') || scanner.ReadChar('+'))
                {
                    _operators.Push(new Operator(c, start, c != '('));
                    continue;
                }

                needOperand = !ReadOperand(scanner, start);
            }
            else if (scanner.ReadChar(')') || scanner.ReadChar(','))
            {
                while (_operators.TryPeek(out var pending) && pending.Symbol != '(')
                    Reduce(_operators.Pop());
                if (!_operators.TryPop(out var open) || (open.Function == null && c == ','))
                    throw Error("Unexpected closing parenthesis or comma.", start);
                if (open.Function != null)
                {
                    if (c != ',')
                        throw Error("Expected a comma and target period.", start);
                    ReadGranularity(scanner, open.Function, open.Offset);
                }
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
        if (!checkUnits)
            output = output with { Unit = outputUnit ?? "" };
        else if (outputUnit != null && outputUnit != output.Unit)
            throw Error("The output unit must match the inferred series unit.", 0, text.Length);

        var tree = new FormulaTree(FormulaEngine.LanguageVersion, [.. _nodes], [.. _offsets]);
        return (tree, output, _dependencies);
    }

    private void Token(int start)
    {
        if (++_tokens > FormulaTree.MaxTokens)
            throw Error("Limit the expression to 2,048 tokens.", start);
    }

    private bool ReadOperand(Scanner scanner, int start)
    {
        if (char.IsAsciiLetterLower(scanner.Cursor.Current))
        {
            scanner.ReadWhile(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '_', out var name);
            scanner.SkipWhiteSpaceOrNewLine();
            if (scanner.ReadChar('('))
            {
                if (FormulaRollups.ParseFunction(name.ToString()) is null)
                    throw Error("Unknown function.", start, name.Length);
                Token(scanner.Cursor.Offset - 1);
                _operators.Push(new Operator('(', start, Function: name.ToString()));
                return false;
            }
            if (resolve(name.ToString()) is not { } series)
                throw Error("Unknown formula name.", start, name.Length);
            if (_dependencies.TryAdd(series.Id, series.Granularity) && _dependencies.Count > FormulaTree.MaxDependencies)
                throw Error("Limit the formula to 100 distinct series.", start, name.Length);
            Push(new Reference(series.Id), start, new FormulaShape(series.Unit ?? "", series.Granularity, series.Alignment), 1);
            return true;
        }

        const NumberOptions number = NumberOptions.AllowDecimalSeparator | NumberOptions.AllowExponent;
        if (!scanner.ReadDecimal(number, out var literal))
            throw Error("Expected a lowercase formula name, number or parenthesized expression.", start);
        if (!double.TryParse(literal, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
            || !double.IsFinite(value))
            throw Error("Use a finite number.", start, literal.Length);
        Push(new Literal(value), start, null, 1);
        return true;
    }

    private void ReadGranularity(Scanner scanner, string function, int offset)
    {
        scanner.SkipWhiteSpaceOrNewLine();
        int start = scanner.Cursor.Offset;
        Token(start);
        scanner.ReadWhile(char.IsAsciiLetterOrDigit, out var literal);
        var target = FormulaRollups.TargetGranularity(literal.ToString());
        if (target == Granularity.NonStandard)
            throw Error("Expected a supported target period, such as 1h or 1mo.", start, literal.Length);
        scanner.SkipWhiteSpaceOrNewLine();
        Token(scanner.Cursor.Offset);
        if (!scanner.ReadChar(')'))
            throw Error("Expected a closing parenthesis after the period.", scanner.Cursor.Offset, 0);

        var input = _terms.Pop();
        if (input.Shape is not { } shape)
            throw Error("A roll-up requires a time series.", offset, function.Length);
        if (!FormulaRollups.Supports(shape.Granularity, target))
            throw Error("Choose a strictly coarser period on the same UTC grid.", start, literal.Length);
        var result = shape with { Granularity = target, Unit = function == "count" ? "count" : shape.Unit };
        Push(new Rollup(function, input.Index, target), offset, result, input.Depth + 1);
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

    private FormulaShape? ResolveShape(FormulaShape? left, FormulaShape? right, Operator op)
    {
        if (right == null)
            return left;
        if (left == null)
        {
            if (op.Symbol is '-' or '/')
                throw Error("A scalar cannot subtract or divide a series.", op.Offset);
            return right;
        }
        if (left.Granularity != right.Granularity || left.Alignment != right.Alignment)
            throw Error("Series must have the same period and alignment.", op.Offset);
        if (!checkUnits)
            return left;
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

    private void Push(Expression node, int start, FormulaShape? shape, int depth)
    {
        if (depth > FormulaTree.MaxDepth)
            throw Error("Limit the expression tree to 64 levels.", start);
        _terms.Push(new Term(_nodes.Count, depth, shape));
        _nodes.Add(node);
        _offsets.Add(start);
    }

    private static FormulaException Error(string message, int start, int length = 1) =>
        new(new FormulaDiagnostic(message, start, length));
}
