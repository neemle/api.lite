using System.Globalization;
using System.Numerics;

namespace Neemle.Api.Lite;

public readonly struct NumericFieldLexeme
{
    public const long MaxSafeInteger = 9007199254740991;
    public const int MaxPercent = 100;
    public const int MaxTokenLength = 256;

    public static readonly string MaxSafeIntegerText = MaxSafeInteger.ToString(CultureInfo.InvariantCulture);

    private const int MaxExactDigits = 19;
    private const int MaxPercentDigits = 17;
    private const long ExponentSaturation = 1_000_000_000;
    private const long PercentSmallestLeadingExponent = -300;

    private enum Form : byte
    {
        Malformed = 0,
        Overlong,
        Number,
    }

    private readonly Form _form;
    private readonly bool _negative;
    private readonly int _digits;
    private readonly ulong _significand;
    private readonly long _exponent;

    private NumericFieldLexeme(Form form, bool negative, int digits, ulong significand, long exponent)
    {
        _form = form;
        _negative = negative;
        _digits = digits;
        _significand = significand;
        _exponent = exponent;
    }

    public bool IsWellFormed => _form != Form.Malformed;

    public bool IsOverlong => _form == Form.Overlong;

    public static NumericFieldLexeme FromToken(ReadOnlySpan<char> token) => Scan(token);

    public static NumericFieldLexeme FromToken(ReadOnlySpan<byte> utf8Token) => Scan(utf8Token);

    public bool IsIntegralWithin(long max, bool allowNegative)
    {
        if (max < 0 || max > MaxSafeInteger) throw new ArgumentOutOfRangeException(nameof(max));
        if (_form != Form.Number) return false;
        if (_digits == 0) return true;
        if (_negative && !allowNegative) return false;
        if (_exponent < 0) return false;
        if (_digits + _exponent > MaxExactDigits) return false;

        var value = _significand;
        for (long i = 0; i < _exponent; i++) value *= 10;
        return value <= (ulong)max;
    }

    public bool IsPercentInRange()
    {
        if (_form != Form.Number) return false;
        if (_digits == 0) return true;
        if (_negative) return false;
        if (_digits > MaxPercentDigits) return false;
        if (_digits + _exponent - 1 < PercentSmallestLeadingExponent) return false;

        var integerDigits = _digits + _exponent;
        if (integerDigits <= 2) return true;
        return integerDigits == 3 && _digits == 1 && _significand == 1;
    }

    private static NumericFieldLexeme Scan<T>(ReadOnlySpan<T> token) where T : unmanaged, IBinaryInteger<T>
    {
        if (token.Length > MaxTokenLength) return new NumericFieldLexeme(Form.Overlong, false, 0, 0, 0);

        var i = 0;
        var negative = false;
        if (i < token.Length && At(token, i) == '-')
        {
            negative = true;
            i++;
        }

        if (i >= token.Length) return default;

        var significand = new Significand();
        var first = At(token, i);
        if (first == '0') i++;
        else if (IsDigit(first))
            while (i < token.Length && IsDigit(At(token, i))) significand.Add(At(token, i++) - '0');
        else return default;

        var fractionDigits = 0;
        if (i < token.Length && At(token, i) == '.')
        {
            i++;
            var start = i;
            while (i < token.Length && IsDigit(At(token, i)))
            {
                significand.Add(At(token, i++) - '0');
                fractionDigits++;
            }

            if (i == start) return default;
        }

        long written = 0;
        if (i < token.Length && At(token, i) is 'e' or 'E')
        {
            i++;
            var exponentNegative = false;
            if (i < token.Length && At(token, i) is '+' or '-')
            {
                exponentNegative = At(token, i) == '-';
                i++;
            }

            var start = i;
            while (i < token.Length && IsDigit(At(token, i)))
            {
                if (written < ExponentSaturation) written = written * 10 + (At(token, i) - '0');
                i++;
            }

            if (i == start) return default;
            written = Math.Min(written, ExponentSaturation);
            if (exponentNegative) written = -written;
        }

        if (i != token.Length) return default;

        return new NumericFieldLexeme(
            Form.Number, negative, significand.Count, significand.Value,
            written - fractionDigits + significand.TrailingZeros);
    }

    private static int At<T>(ReadOnlySpan<T> token, int index) where T : unmanaged, IBinaryInteger<T> =>
        int.CreateTruncating(token[index]);

    private static bool IsDigit(int c) => c is >= '0' and <= '9';

    private struct Significand
    {
        public int Count;
        public ulong Value;
        public int TrailingZeros;

        public void Add(int digit)
        {
            if (digit == 0)
            {
                if (Count > 0) TrailingZeros++;
                return;
            }

            var next = Count + TrailingZeros + 1;
            if (next <= MaxExactDigits)
            {
                for (var k = 0; k < TrailingZeros; k++) Value *= 10;
                Value = Value * 10 + (ulong)digit;
            }

            Count = next;
            TrailingZeros = 0;
        }
    }
}
