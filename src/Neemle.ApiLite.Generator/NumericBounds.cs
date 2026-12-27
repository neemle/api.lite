using System;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

// What [Minimum] and [Maximum] (APIL-95, APIL-72 L08) read from a member and from the bound, and the shape of the
// comparison the validator is given. A rule's Args are [shape, nullable, literal, text, exclusive]: how the member is
// compared, whether its subject is a Nullable (so a null passes by the lifted comparison), the bound as C# text of the
// type it is compared in, the bound as the message writes it ({Min}, {Max}), and "exclusive" when the attribute was
// written with Exclusive = true (the bound itself is refused), else "".
internal static class NumericBounds
{
    // The member is compared as a long (every integral type but ulong), as a ulong, as a decimal, or as a double.
    internal const string ShapeLong = "long";
    internal const string ShapeUnsigned = "ulong";
    internal const string ShapeDecimal = "decimal";
    internal const string ShapeDouble = "double";

    internal const string Nullable = "nullable";

    internal const string Exclusive = "exclusive";

    internal const string ExclusiveName = "Exclusive";

    internal const string AcceptedTypes =
        "byte, sbyte, short, ushort, int, uint, long, ulong, float, double and decimal, and the nullable of each";

    // The type a member is, when a number the attributes take. Accepts looks at the type itself and at nothing it
    // holds (no base type, no type argument), so the type gate needs no look through a generic outer type
    // (ValidationRules.ContainsTypeParameter); Takes sees the Nullable and the wrapper around it.
    internal static bool Accepts(ITypeSymbol type) => type.SpecialType is SpecialType.System_Byte
        or SpecialType.System_SByte or SpecialType.System_Int16 or SpecialType.System_UInt16
        or SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Int64
        or SpecialType.System_UInt64 or SpecialType.System_Single or SpecialType.System_Double
        or SpecialType.System_Decimal;

    // The bound the attribute was written with: the (long) constructor gives a long, the (double) one a double. An
    // attribute the compiler could not bind has none, and reads as a bound of 0, as the length rules do.
    internal static EquatableArray<string> Args(ITypeSymbol type, AttributeData attribute)
    {
        var nullable = type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;
        var inner = nullable ? ((INamedTypeSymbol)type).TypeArguments[0] : type;
        var flag = nullable ? Nullable : "";
        var bound = attribute.ConstructorArguments.FirstOrDefault().Value switch
        {
            double real => Real(inner, flag, real),
            long whole => Whole(inner, flag, whole),
            _ => Whole(inner, flag, 0),
        };
        return [.. bound, IsExclusive(attribute) ? Exclusive : ""];
    }

    internal static bool IsExclusive(AttributeData attribute) => ValidationKind.NamedFlag(attribute, ExclusiveName);

    // What is wrong with the bound the attribute was written with, for a member of this type, as the reason (APILITE042),
    // or null when nothing is. The reasons are tried in turn and the first is the one reported, so a bound is reported
    // once: a (double) bound that the member cannot be compared with (APIL-95), then a whole-number bound outside the
    // range of an integral member (APIL-97).
    internal static string? Problem(ITypeSymbol type, AttributeData attribute)
    {
        var inner = Inner(type);
        var bound = Bound(attribute);
        return NotComparable(inner, bound) ?? OutOfRange(inner, bound);
    }

    // The bound the attribute was written with: a double or a long. An attribute the compiler could not bind has none,
    // and reads as a bound of 0 (as Args reads it).
    private static object Bound(AttributeData attribute) =>
        attribute.ConstructorArguments.FirstOrDefault().Value is double or long
            ? attribute.ConstructorArguments.First().Value! : 0L;

    // The type of the number a member holds: the member's own, the one inside a Nullable, the one inside an Optional or a
    // Clearable (and the one inside the Nullable they hold).
    private static ITypeSymbol Inner(ITypeSymbol type)
    {
        var held = ValidationKind.Wrapped(type)?.Type ?? type;
        return held.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
            ? ((INamedTypeSymbol)held).TypeArguments[0] : held;
    }

    // A bound written with the (double) constructor that the member cannot be compared with: NaN and the infinities are
    // no bound for any number, and a finite one is no bound for a member compared in decimal (an integral type or
    // decimal) when decimal cannot hold it, outside its range or with more digits than it keeps. A float or a double
    // member compares as a double and takes any finite bound; a bound of the (long) constructor is exact in every type.
    private static string? NotComparable(ITypeSymbol inner, object bound)
    {
        if (bound is not double real) return null;
        if (!double.IsFinite(real)) return "a bound that is not NaN or an infinity";
        if (inner.SpecialType is SpecialType.System_Single or SpecialType.System_Double) return null;
        var text = EndpointEmit.Digits(real);
        return DecimalLiteral(text) is null ? $"a bound that decimal holds exactly ({text} is not one)" : null;
    }

    // A whole-number bound outside the range of an integral member: Maximum(300) on a byte, Minimum(-1) on a uint, any
    // negative bound on a ulong. The member's own limits are the only ones: a float, a double and a decimal take every
    // bound that is a number, and a bound with a fraction is never reported (it compares exactly in decimal, between two
    // integers). The report is the bound as the message writes it.
    private static string? OutOfRange(ITypeSymbol inner, object bound)
    {
        if (Limits(inner.SpecialType) is not var (low, high)) return null;
        var number = AsDecimal(bound);
        return number == decimal.Truncate(number) && (number < low || number > high)
            ? $"a bound inside the range of {inner.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)} "
              + $"({low.ToString(CultureInfo.InvariantCulture)} to {high.ToString(CultureInfo.InvariantCulture)}; "
              + $"{BoundDigits(bound)} is not)"
            : null;
    }

    // The limits of an integral type (decimal holds each exactly), or null for any other.
    private static (decimal Low, decimal High)? Limits(SpecialType type) => type switch
    {
        SpecialType.System_Byte => (byte.MinValue, byte.MaxValue),
        SpecialType.System_SByte => (sbyte.MinValue, sbyte.MaxValue),
        SpecialType.System_Int16 => (short.MinValue, short.MaxValue),
        SpecialType.System_UInt16 => (ushort.MinValue, ushort.MaxValue),
        SpecialType.System_Int32 => (int.MinValue, int.MaxValue),
        SpecialType.System_UInt32 => (uint.MinValue, uint.MaxValue),
        SpecialType.System_Int64 => (long.MinValue, long.MaxValue),
        SpecialType.System_UInt64 => (ulong.MinValue, ulong.MaxValue),
        _ => null,
    };

    private static string BoundDigits(object bound) => bound is double real ? EndpointEmit.Digits(real) : Whole((long)bound);

    // The two bounds of one member that no number can meet, as the reason (APILITE042), or null when one can: the minimum
    // is above the maximum, or equal to it with either of them exclusive (APIL-97). The member compares as a double when
    // it is a float or a double (a bound is the double it is compared as), and in decimal for any other type, where a
    // bound that passed Problem is held exactly. The caller has judged each bound with Problem and passes only bounds
    // that have none.
    internal static string? Contradiction(ITypeSymbol type, AttributeData minimum, AttributeData maximum)
    {
        var low = Bound(minimum);
        var high = Bound(maximum);
        var exclusive = IsExclusive(minimum) || IsExclusive(maximum);
        var order = Inner(type).SpecialType is SpecialType.System_Single or SpecialType.System_Double
            ? AsDouble(low).CompareTo(AsDouble(high))
            : AsDecimal(low).CompareTo(AsDecimal(high));
        return order > 0 || (order == 0 && exclusive)
            ? $"bounds that leave a number to accept (the minimum {BoundDigits(low)}{Marked(minimum)} "
              + $"and the maximum {BoundDigits(high)}{Marked(maximum)} leave none)"
            : null;
    }

    private static string Marked(AttributeData attribute) => IsExclusive(attribute) ? " (exclusive)" : "";

    private static double AsDouble(object bound) => bound is double real ? real : (long)bound;

    // The bound as the decimal it is compared as: a (long) bound is exact, and a (double) bound is its ExactLiteral,
    // which there is for every bound that has no Problem (the caller's precondition).
    private static decimal AsDecimal(object bound) => bound is double real
        ? Number(ExactLiteral(real)!.TrimEnd('m'))
        : (long)bound;

    private static string Whole(long value) => value.ToString(CultureInfo.InvariantCulture);

    // A bound written with the (long) constructor: exact in the integral types and in decimal, and a double only for a
    // member that is one.
    private static EquatableArray<string> Whole(ITypeSymbol inner, string flag, long bound) => inner.SpecialType switch
    {
        SpecialType.System_UInt64 when bound >= 0 => [ShapeUnsigned, flag, Whole(bound) + "UL", Whole(bound)],
        SpecialType.System_UInt64 or SpecialType.System_Decimal => [ShapeDecimal, flag, Whole(bound) + "m", Whole(bound)],
        // Every long is a finite float.
        SpecialType.System_Single => [ShapeDouble, flag, SingleLiteral(bound)!, Whole(bound)],
        SpecialType.System_Double => [ShapeDouble, flag, EndpointEmit.Digits((double)bound) + "D", Whole(bound)],
        _ => [ShapeLong, flag, Whole(bound) + "L", Whole(bound)],
    };

    // A bound written with the (double) constructor. A float member compares with the bound rounded to float, so that a
    // value that is the bound's own digits is the bound; a double member compares as a double. Any other member
    // compares in decimal, with the ExactLiteral of the bound; a bound decimal cannot hold (outside its range, or more
    // digits than it keeps) is compared in double instead.
    private static EquatableArray<string> Real(ITypeSymbol inner, string flag, double bound)
    {
        var text = EndpointEmit.Digits(bound);
        var decimalBound = inner.SpecialType is SpecialType.System_Single or SpecialType.System_Double
            ? null : ExactLiteral(bound);
        if (decimalBound is { } held) return [ShapeDecimal, flag, held, Named(bound)];
        var single = inner.SpecialType == SpecialType.System_Single ? SingleLiteral(bound) : null;
        return [ShapeDouble, flag, single ?? DoubleLiteral(bound, text), text];
    }

    // The bound as the decimal literal it is compared with, or null when decimal does not hold it. A whole-number bound
    // is the integer its double holds, every digit of it: the shortest round-trip text can name a neighbour (2^58 reads
    // 288230376151711740, four below), and a value equal to the bound would be refused. A bound with a fraction is read
    // as its shortest round-trip text, the digits it was written with.
    internal static string? ExactLiteral(double bound)
    {
        if (double.IsInfinity(bound) || Math.Floor(bound) != bound) return DecimalLiteral(EndpointEmit.Digits(bound));
        var whole = new BigInteger(bound).ToString(CultureInfo.InvariantCulture);
        return decimal.TryParse(whole, NumberStyles.Integer, CultureInfo.InvariantCulture, out _) ? whole + "m" : null;
    }

    // The bound as a refusal and a published schema name it where it is compared in decimal: its shortest round-trip
    // text, or, where that text writes another number than the one compared, the digits of the one compared.
    internal static string Named(double bound)
    {
        var text = EndpointEmit.Digits(bound);
        if (ExactLiteral(bound)?.TrimEnd('m') is not { } compared) return text;
        // The shortest text of the largest double decimal holds is inside decimal's range too: the parse cannot fail.
        return Number(text) == Number(compared) ? text : compared;
    }

    // The same for a query parameter, where only a long and a decimal are compared in decimal.
    internal static string Named(string? queryType, double bound) =>
        queryType is "long" or "decimal" ? Named(bound) : EndpointEmit.Digits(bound);

    private static decimal Number(string text) =>
        decimal.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);

    // The text of the bound as a decimal literal, or null when decimal does not hold the digits of the bound's shortest
    // round-trip text. The parse refuses a value outside the range of decimal and rounds one that has more than 28
    // decimal places, so a decimal that comes back with other significant digits than the text is not the bound. The
    // decision is on the digits, not on a cast of the decimal back to a double (that cast is not exact: it refuses a
    // bound decimal holds, and accepts one the parse rounded). Equal digits are the same number: a rounding of the parse
    // moves the value by less than 1E-28, which cannot give the digits of a text of other magnitude.
    internal static string? DecimalLiteral(string text)
    {
        if (!decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var held)) return null;
        var literal = held.ToString(CultureInfo.InvariantCulture);
        return Significant(text) == Significant(literal) ? literal + "m" : null;
    }

    // The significant digits of a number written as a text: the plain or the exponent form of a double ("R"), or the
    // plain text of a decimal. No sign, no point, no leading or trailing zero (100, 1E+2 and 100.00 give 1).
    private static string Significant(string text)
    {
        var mantissa = text.TrimStart('-');
        var mark = mantissa.IndexOf('E');
        if (mark >= 0) mantissa = mantissa[..mark];
        return mantissa.Replace(".", "").Trim('0');
    }

    // The bound as a float literal, the same digits with the suffix F, or null when float has no finite form of it.
    internal static string? SingleLiteral(double bound) =>
        float.IsFinite((float)bound) ? EndpointEmit.Digits(bound) + "F" : null;

    private static string DoubleLiteral(double bound, string text) =>
        double.IsNaN(bound) ? "double.NaN"
        : double.IsPositiveInfinity(bound) ? "double.PositiveInfinity"
        : double.IsNegativeInfinity(bound) ? "double.NegativeInfinity"
        : text + "D";
}

// A bound as the message writes it: the text NumericBounds.Named gives for a double bound, and the exact digits of
// a long bound, whatever the culture the generator runs in.
internal sealed class BoundText(string text) : IFormattable
{
    public string ToString(string? format, IFormatProvider? formatProvider) => text;
}
