using System.Globalization;
using System.Numerics;

namespace Aion.Assertions;

// A value passes when |actual - expected| <= max(absolute, relative * |expected|).
// Identical values (including equal infinities and signed zeros) always pass; NaN and other
// nonfinite pairs fail. Integer and decimal values are compared exactly using power-of-ten
// rationals, so neither precision nor overflow affects the verdict. Other types compute in T.
internal readonly struct ValueTolerance<T> where T : struct, INumber<T>
{
    private static readonly bool IsExactType =
        typeof(T) == typeof(decimal) ||
        typeof(T).GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IBinaryInteger<>));

    private readonly T _absolute;
    private readonly double _relative;

    private ValueTolerance(T absolute, double relative)
    {
        _absolute = absolute;
        _relative = relative;
    }

    internal static ValueTolerance<T> Exact => new(T.Zero, 0d);

    internal static ValueTolerance<T> Create(
        T absoluteTolerance, double relativeTolerance = 0d,
        string absoluteName = "absoluteTolerance", string relativeName = "relativeTolerance")
    {
        if (!T.IsFinite(absoluteTolerance) || absoluteTolerance < T.Zero)
            throw new ArgumentOutOfRangeException(absoluteName, "Tolerance must be finite and nonnegative.");
        if (!double.IsFinite(relativeTolerance) || relativeTolerance < 0d)
            throw new ArgumentOutOfRangeException(relativeName, "Relative tolerance must be finite and nonnegative.");
        return new(absoluteTolerance, relativeTolerance);
    }

    private bool HasRelative => _relative != 0d;

    internal string Format(T value) => value.ToString(null, CultureInfo.InvariantCulture);

    internal bool Matches(T expected, T actual, out string detail)
    {
        detail = string.Empty;
        if (expected == actual)
            return true;

        string difference, threshold;
        bool matches;
        if (!T.IsFinite(expected) || !T.IsFinite(actual))
        {
            matches = false;
            difference = "undefined for nonfinite values";
            threshold = HasRelative ? "not applicable" : Format(_absolute);
        }
        else if (IsExactType)
        {
            matches = MatchesExactly(expected, actual, out difference, out threshold);
        }
        else
        {
            matches = MatchesInT(expected, actual, out difference, out threshold);
        }

        if (matches)
            return true;

        var tolerance = HasRelative
            ? $"{threshold} (absolute {Format(_absolute)}, relative {_relative.ToString("R", CultureInfo.InvariantCulture)})"
            : threshold;
        detail = $"Expected {Format(expected)}. Actual {Format(actual)}. Difference {difference}. Tolerance {tolerance}.";
        return false;
    }

    private bool MatchesExactly(T expected, T actual, out string difference, out string threshold)
    {
        var e = Rational.From(expected);
        var distance = (Rational.From(actual) - e).Abs();
        var limit = Rational.From(_absolute);
        if (HasRelative && !T.IsZero(expected))
            limit = Rational.Max(limit, Rational.FromDouble(_relative) * e.Abs());

        try
        {
            difference = Format(actual > expected ? checked(actual - expected) : checked(expected - actual));
        }
        catch (OverflowException)
        {
            difference = distance.ToString();
        }

        threshold = HasRelative ? limit.ToString() : Format(_absolute);
        return distance.CompareTo(limit) <= 0;
    }

    private bool MatchesInT(T expected, T actual, out string difference, out string threshold)
    {
        var relative = HasRelative ? T.CreateSaturating(_relative) : T.Zero;
        var distance = T.Abs(actual - expected);
        var limit = _absolute;
        var applyRelative = HasRelative && !T.IsZero(expected);
        if (applyRelative)
            limit = T.Max(limit, relative * T.Abs(expected));

        difference = T.IsFinite(distance) ? Format(distance) : "outside the numeric type's range";
        threshold = Format(limit);
        if (T.IsFinite(distance) && T.IsFinite(limit))
            return distance <= limit;

        // Halving is exact for values large enough to overflow, so compare half-scale magnitudes.
        var two = T.One + T.One;
        var halfDistance = T.Abs(actual / two - expected / two);
        var halfLimit = _absolute / two;
        if (applyRelative)
            halfLimit = T.Max(halfLimit, relative / two * T.Abs(expected));
        return !T.IsFinite(halfLimit) || halfDistance <= halfLimit;
    }

    // Value = Mantissa / 10^Scale with Scale >= 0.
    private readonly record struct Rational(BigInteger Mantissa, int Scale) : IComparable<Rational>
    {
        internal static Rational From(T value)
        {
            if (typeof(T) == typeof(decimal))
            {
                var d = (decimal)(object)value;
                var bits = decimal.GetBits(d);
                var mantissa = ((BigInteger)(uint)bits[2] << 64) | ((BigInteger)(uint)bits[1] << 32) | (uint)bits[0];
                return new(d < 0 ? -mantissa : mantissa, (bits[3] >> 16) & 0xFF);
            }

            return new(BigInteger.CreateChecked(value), 0);
        }

        // Uses the shortest round-trip decimal text, so 0.3 means exactly 3/10.
        internal static Rational FromDouble(double value)
        {
            var text = value.ToString("R", CultureInfo.InvariantCulture);
            var exponent = 0;
            var e = text.IndexOfAny(['E', 'e']);
            if (e >= 0)
            {
                exponent = int.Parse(text.AsSpan(e + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
                text = text[..e];
            }

            var point = text.IndexOf('.');
            if (point >= 0)
            {
                exponent -= text.Length - point - 1;
                text = text.Remove(point, 1);
            }

            var mantissa = BigInteger.Parse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            return exponent >= 0 ? new(mantissa * BigInteger.Pow(10, exponent), 0) : new(mantissa, -exponent);
        }

        internal Rational Abs() => new(BigInteger.Abs(Mantissa), Scale);

        internal static Rational Max(Rational left, Rational right) => left.CompareTo(right) >= 0 ? left : right;

        public static Rational operator -(Rational left, Rational right)
        {
            var scale = Math.Max(left.Scale, right.Scale);
            return new(left.Rescale(scale) - right.Rescale(scale), scale);
        }

        public static Rational operator *(Rational left, Rational right) =>
            new(left.Mantissa * right.Mantissa, left.Scale + right.Scale);

        public int CompareTo(Rational other)
        {
            var scale = Math.Max(Scale, other.Scale);
            return Rescale(scale).CompareTo(other.Rescale(scale));
        }

        private BigInteger Rescale(int scale) => Mantissa * BigInteger.Pow(10, scale - Scale);

        public override string ToString()
        {
            var digits = BigInteger.Abs(Mantissa).ToString(CultureInfo.InvariantCulture);
            var sign = Mantissa.Sign < 0 ? "-" : string.Empty;
            if (Scale == 0)
                return sign + digits;

            digits = digits.PadLeft(Scale + 1, '0');
            var text = digits[..^Scale] + "." + digits[^Scale..];
            return sign + text.TrimEnd('0').TrimEnd('.');
        }
    }
}
