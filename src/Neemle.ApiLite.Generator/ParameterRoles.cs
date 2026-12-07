using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

// The classification of an action parameter, in ONE place. The endpoint generator (what it binds), the OpenAPI
// generator (what it documents), the parameter-documentation check (what it can describe) and the body graph (which
// types the JSON codecs must cover) all ask here, so a parameter one of them calls a body is a body for the others.
// The order is the precedence: the caller, the token, the request, a route token, a query value, and what is left is
// the body.
internal static class ParameterRoles
{
    internal const string CurrentUserAttribute = "Neemle.ApiLite.CurrentUserAttribute";
    internal const string CurrentPatAttribute = "Neemle.ApiLite.CurrentPatAttribute";
    internal const string HttpContextType = "Microsoft.AspNetCore.Http.HttpContext";

    internal static ParameterRole Of(IParameterSymbol parameter, IEnumerable<string> routeTokens)
    {
        if (Carries(parameter, CurrentUserAttribute)) return ParameterRole.Current;
        if (Carries(parameter, CurrentPatAttribute)) return ParameterRole.Pat;
        if (parameter.Type.ToDisplayString() == HttpContextType) return ParameterRole.Context;
        if (routeTokens.Contains(parameter.Name, System.StringComparer.OrdinalIgnoreCase)) return ParameterRole.Route;
        return QueryTypeOf(parameter.Type) is null ? ParameterRole.Body : ParameterRole.Query;
    }

    private static bool Carries(ISymbol symbol, string attribute) =>
        symbol.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == attribute);

    internal static string? QueryTypeOf(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol { IsGenericType: true } list
            && list.TypeArguments.Length == 1
            && list.ConstructedFrom.ToDisplayString() == "System.Collections.Generic.IReadOnlyList<T>"
            && list.TypeArguments[0].SpecialType == SpecialType.System_String)
            return "multi";

        var t = UnderlyingQueryType(type);
        return t.SpecialType switch
        {
            SpecialType.System_String => "string",
            SpecialType.System_Boolean => "bool",
            SpecialType.System_Int32 => "int",
            SpecialType.System_Int64 => "long",
            SpecialType.System_Double => "double",
            SpecialType.System_Single => "float",
            SpecialType.System_Decimal => "decimal",
            SpecialType.System_DateTime => "datetime",
            _ => t.ToDisplayString() switch
            {
                "System.Guid" => "guid",
                "System.DateOnly" => "dateonly",
                _ => null,
            },
        };
    }

    private static ITypeSymbol UnderlyingQueryType(ITypeSymbol type) =>
        type is INamedTypeSymbol { IsGenericType: true } n
        && n.ConstructedFrom.SpecialType == SpecialType.System_Nullable_T
            ? n.TypeArguments[0]
            : type;

    internal static bool IsOptionalQuery(ITypeSymbol type) =>
        (type is INamedTypeSymbol { IsGenericType: true } n
            && n.ConstructedFrom.SpecialType == SpecialType.System_Nullable_T)
        || (type.IsReferenceType && type.NullableAnnotation == NullableAnnotation.Annotated);
}
