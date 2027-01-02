using System;
using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

internal static class DeclaredDefault
{
    internal static string? Of(IParameterSymbol parameter) =>
        RequiredMembers.Defaulted(parameter, parameter.Type)
            ? Written(parameter.ExplicitDefaultValue, parameter.Type)
            : null;

    internal static CsExpression Or(CsExpression sent, string declared) =>
        Cs.Binary(CsOperator.Coalesce, sent, Cs.RawExpression(declared));

    internal static CsExpression Kept(CsExpression sent, string declared) =>
        McpToolEmit.Conditional(CsEmit.IsNull(sent), Cs.RawExpression(declared), sent);

    internal static CsExpression OrWhenEmpty(CsExpression sent, string declared)
    {
        var empty = EndpointEmit.Global("System.String").Member("IsNullOrEmpty").Call(sent);
        return McpToolEmit.Conditional(empty, Cs.RawExpression(declared), sent);
    }

    private static string Written(object? value, ITypeSymbol type) => value switch
    {
        null => "default(" + type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + ")",
        string text => SymbolDisplay.FormatLiteral(text, true),
        bool flag => flag ? "true" : "false",
        decimal exact => exact.ToString(CultureInfo.InvariantCulture) + "M",
        double real => Bits(real),
        float single => "(float)" + Bits(single),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture)!,
    };

    private static string Bits(double value) =>
        "global::System.BitConverter.Int64BitsToDouble("
        + BitConverter.DoubleToInt64Bits(value).ToString(CultureInfo.InvariantCulture) + "L)";
}
