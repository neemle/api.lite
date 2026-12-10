using System;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

// What [Minimum] and [Maximum] (APIL-95, APIL-72 L08) read from a member and from the bound, and the shape of the
// comparison the validator is given. A rule's Args are [shape, nullable, literal, text]: how the member is compared,
// whether its subject is a Nullable (so a null passes by the lifted comparison), the bound as C# text of the type it is
// compared in, and the bound as the message writes it ({Min}, {Max}).
internal static class NumericBounds
{
    // The member is compared as a long (every integral type but ulong), as a ulong, as a decimal, or as a double.
    internal const string ShapeLong = "long";
    internal const string ShapeUnsigned = "ulong";
    internal const string ShapeDecimal = "decimal";
    internal const string ShapeDouble = "double";

    internal const string Nullable = "nullable";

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
        return attribute.ConstructorArguments.FirstOrDefault().Value switch
        {
            double real => Real(inner, flag, real),
            long whole => Whole(inner, flag, whole),
            _ => Whole(inner, flag, 0),
        };
    }

    // A bound written with the (double) constructor that the member cannot be compared with, as the reason (APILITE042):
    // NaN and the infinities are no bound for any number, and a finite one is no bound for a member compared in decimal
    // (an integral type or decimal) when decimal cannot hold it, outside its range or with more digits than it keeps.
    // A float or a double member compares as a double and takes any finite bound; a bound of the (long) constructor is
    // exact in every type.
    internal static string? Problem(ITypeSymbol type, AttributeData attribute)
    {
        if (attribute.ConstructorArguments.FirstOrDefault().Value is not double real) return null;
        if (!double.IsFinite(real)) return "a bound that is not NaN or an infinity";
        var held = ValidationKind.Wrapped(type)?.Type ?? type;
        var inner = held.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
            ? ((INamedTypeSymbol)held).TypeArguments[0] : held;
        if (inner.SpecialType is SpecialType.System_Single or SpecialType.System_Double) return null;
        var text = EndpointEmit.Digits(real);
        return DecimalLiteral(text) is null ? $"a bound that decimal holds exactly ({text} is not one)" : null;
    }

    private static string Whole(long value) => value.ToString(CultureInfo.InvariantCulture);

    // A bound written with the (long) constructor: exact in the integral types and in decimal, and a double only for a
    // member that is one.
    private static EquatableArray<string> Whole(ITypeSymbol inner, string flag, long bound) => inner.SpecialType switch
    {
        SpecialType.System_UInt64 when bound >= 0 => [ShapeUnsigned, flag, Whole(bound) + "UL", Whole(bound)],
        SpecialType.System_UInt64 or SpecialType.System_Decimal => [ShapeDecimal, flag, Whole(bound) + "m", Whole(bound)],
        SpecialType.System_Single or SpecialType.System_Double =>
            [ShapeDouble, flag, EndpointEmit.Digits((double)bound) + "D", Whole(bound)],
        _ => [ShapeLong, flag, Whole(bound) + "L", Whole(bound)],
    };

    // A bound written with the (double) constructor. A float or a double member compares as a double. Any other member
    // compares in decimal, exactly, through the shortest round-trip text of the bound, when decimal holds that value;
    // a bound it cannot hold (outside its range, or more digits than it keeps) is compared in double instead.
    private static EquatableArray<string> Real(ITypeSymbol inner, string flag, double bound)
    {
        var text = EndpointEmit.Digits(bound);
        var decimalBound = inner.SpecialType is SpecialType.System_Single or SpecialType.System_Double
            ? null : DecimalLiteral(text);
        return decimalBound is { } held
            ? [ShapeDecimal, flag, held, text]
            : [ShapeDouble, flag, DoubleLiteral(bound, text), text];
    }

    // The text of the bound as a decimal literal, or null when decimal does not hold the digits of the bound's shortest
    // round-trip text. The parse refuses a value outside the range of decimal and rounds one that has more than 28
    // decimal places, so a decimal that comes back with other significant digits than the text is not the bound. The
    // decision is on the digits, not on a cast of the decimal back to a double (that cast is not exact: it refuses a
    // bound decimal holds, and accepts one the parse rounded). Equal digits are the same number: a rounding of the parse
    // moves the value by less than 1E-28, which cannot give the digits of a text of other magnitude.
    private static string? DecimalLiteral(string text)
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

    private static string DoubleLiteral(double bound, string text) =>
        double.IsNaN(bound) ? "double.NaN"
        : double.IsPositiveInfinity(bound) ? "double.PositiveInfinity"
        : double.IsNegativeInfinity(bound) ? "double.NegativeInfinity"
        : text + "D";
}

// A bound as the message writes it: the text is the one EndpointEmit.Digits gives for a double bound, and the exact
// digits of a long bound, whatever the culture the generator runs in.
internal sealed class BoundText(string text) : IFormattable
{
    public string ToString(string? format, IFormatProvider? formatProvider) => text;
}
