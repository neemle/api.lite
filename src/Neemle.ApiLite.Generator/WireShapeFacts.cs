using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Neemle.JsonLite.Emit;

namespace Neemle.ApiLite.Generator;

// APIL-268: reads the facts of a WireShape's values, members and types from the symbols, so that no consumer of the
// shape reads one again.
internal static class WireShapeFacts
{
    // The marker that pins a field number, read by name: the attribute ships with the leaf that serves it.
    private const string Marker = "Neemle.ApiLite.GrpcFieldAttribute";

    // The version whose form of an exclusive bound is one keyword with the number, so each keyword stands alone.
    private const string DocumentForm = "3.1.0";

    private static readonly Dictionary<SpecialType, WireShape.Kind> Special = new()
    {
        [SpecialType.System_Boolean] = WireShape.Kind.Bool,
        [SpecialType.System_SByte] = WireShape.Kind.SByte,
        [SpecialType.System_Int16] = WireShape.Kind.Int16,
        [SpecialType.System_Int32] = WireShape.Kind.Int32,
        [SpecialType.System_Int64] = WireShape.Kind.Int64,
        [SpecialType.System_Byte] = WireShape.Kind.Byte,
        [SpecialType.System_UInt16] = WireShape.Kind.UInt16,
        [SpecialType.System_UInt32] = WireShape.Kind.UInt32,
        [SpecialType.System_UInt64] = WireShape.Kind.UInt64,
        [SpecialType.System_Single] = WireShape.Kind.Single,
        [SpecialType.System_Double] = WireShape.Kind.Double,
        [SpecialType.System_Decimal] = WireShape.Kind.Decimal,
        [SpecialType.System_Char] = WireShape.Kind.Char,
        [SpecialType.System_String] = WireShape.Kind.String,
        [SpecialType.System_DateTime] = WireShape.Kind.DateTime,
    };

    internal static WireShape.Kind KindOf(ITypeSymbol type)
    {
        if (type is IArrayTypeSymbol) return WireShape.Kind.Bytes;
        return Special.TryGetValue(type.SpecialType, out var kind)
            ? kind
            : Named(type.OriginalDefinition.ToDisplayString());
    }

    // The scalars the compiler has no special type for (OpenApiBodySchema.Scalar says which they are).
    private static WireShape.Kind Named(string type) => type switch
    {
        "System.Guid" => WireShape.Kind.Guid,
        "System.DateTimeOffset" => WireShape.Kind.DateTimeOffset,
        "System.DateOnly" => WireShape.Kind.DateOnly,
        "System.TimeOnly" => WireShape.Kind.TimeOnly,
        "System.TimeSpan" => WireShape.Kind.TimeSpan,
        "System.Uri" => WireShape.Kind.Uri,
        _ => WireShape.Kind.None,
    };

    internal static WireShape.ThreeState ThreeStateOf(ITypeSymbol declared) =>
        McpEnvelopeSchema.Unwrap(declared).Target.OriginalDefinition.ToDisplayString() switch
        {
            "Neemle.ApiLite.Optional<T>" => WireShape.ThreeState.Optional,
            "Neemle.ApiLite.Clearable<T>" => WireShape.ThreeState.Clearable,
            "Neemle.ApiLite.StrictNumeric<T>" => WireShape.ThreeState.StrictNumeric,
            _ => WireShape.ThreeState.None,
        };

    internal static WireShape.Enumeration Enumerated(INamedTypeSymbol type, string id)
    {
        // The codec keeps one name for a value, the first member's, so an alias is written under that one.
        var written = new Dictionary<decimal, string>();
        var members = new List<WireShape.EnumMember>();
        foreach (var field in type.GetMembers().OfType<IFieldSymbol>())
        {
            var value = Convert.ToDecimal(field.ConstantValue, CultureInfo.InvariantCulture);
            if (!written.TryGetValue(value, out var name)) written.Add(value, name = JsonName(field));
            members.Add(new WireShape.EnumMember(field.Name, name, value));
        }

        return new WireShape.Enumeration(
            id, type.Name, type.GetAttributes().Any(a => a.ClassName() == "System.FlagsAttribute"),
            KindOf(type.EnumUnderlyingType!), [.. members]);
    }

    // As the codec names a member (json.lite's Planner): the first of its member-name attributes that states a string,
    // else the C# name; no naming policy applies.
    private static string JsonName(IFieldSymbol field) => JsonLiteEmitOptions.Default.EnumMemberNameAttributes
        .SelectMany(attribute => field.GetAttributes().Where(a => a.ClassName() == attribute))
        .Select(a => a.ConstructorArguments.FirstOrDefault().Value as string)
        .FirstOrDefault(text => text is not null) ?? field.Name;

    // The body of a type with a validator is checked, and so states its rules, as the OpenAPI document decides it;
    // any other body leads to its types unchecked.
    internal static bool Validated(ITypeSymbol body, IAssemblySymbol host) =>
        McpEnvelopeSchema.Unwrap(body).Target is INamedTypeSymbol named
        && ValidationGenerator.Enforced(named, host).Count > 0;

    // The ids of the messages a value leads to: its own, or those of what it holds.
    internal static IEnumerable<string> Referenced(WireShape.Value value)
    {
        for (var held = value; held is not null; held = held.Element)
            if (held.Form == WireShape.Form.Object) yield return held.Type;
    }

    internal static int? Number(ISymbol symbol) => symbol.GetAttributes()
        .Where(a => a.ClassName() == Marker)
        .Select(a => a.ConstructorArguments is [{ Value: int number }, ..] ? number : (int?)null)
        .FirstOrDefault();

    // The declaration of a property's override slot that the type exposes: the most derived one.
    internal static ISymbol Exposed(INamedTypeSymbol type, ISymbol member)
    {
        if (member is not IPropertySymbol root) return member;
        for (var current = type; !SymbolEqualityComparer.Default.Equals(current, root.ContainingType);
             current = current.BaseType!)
            foreach (var property in current.GetMembers(root.Name).OfType<IPropertySymbol>())
                if (ValidationGenerator.Chain(property).Contains(root, SymbolEqualityComparer.Default))
                    return property;
        return root;
    }

    // Pinned on the member, on what it overrides, on the positional parameter of a record that declares it, or on the
    // parameter of the constructor the codec calls that binds it.
    internal static int? NumberOf(
        INamedTypeSymbol owner, ISymbol member, IAssemblySymbol host, bool systemTextJson) =>
        Carriers(owner, member, host, systemTextJson).Select(Number).FirstOrDefault(number => number is not null);

    private static IEnumerable<ISymbol> Carriers(
        INamedTypeSymbol owner, ISymbol member, IAssemblySymbol host, bool systemTextJson)
    {
        if (member is not IPropertySymbol property) return [member];
        var declarations = ValidationGenerator.Chain(property).ToArray();
        var bound = declarations
            .Select(declared => WireMembers.Parameter(declared, declared.ContainingType, host, systemTextJson))
            .Prepend(WireMembers.Parameter(property, owner, host, systemTextJson))
            .OfType<IParameterSymbol>();
        return declarations.Cast<ISymbol>().Concat(declarations.SelectMany(Positional)).Concat(bound);
    }

    // The parameter a positional record declares the property with: the two share their source.
    private static IEnumerable<IParameterSymbol> Positional(IPropertySymbol property) =>
        property.ContainingType.InstanceConstructors
            .SelectMany(constructor => constructor.Parameters)
            .Where(parameter => parameter.DeclaringSyntaxReferences.Select(Source)
                .Intersect(property.DeclaringSyntaxReferences.Select(Source)).Any());

    private static (SyntaxTree, TextSpan) Source(SyntaxReference reference) => (reference.SyntaxTree, reference.Span);

    // What REST publishes of a member's rules, asked of the writer of the OpenAPI document. A rule restated on an
    // override is written under allOf there, and is listed with the others here.
    internal static EquatableArray<WireShape.Rule> Published(
        IReadOnlyList<ValidationRule> rules, bool publishExisting)
    {
        var written = ValidationSchemaKeywords.Render(rules, publishExisting, DocumentForm);
        if (written.Length == 0) return [];
        using var parsed = JsonDocument.Parse("{" + written.Substring(1) + "}");
        return [.. parsed.RootElement.EnumerateObject().SelectMany(Stated)];
    }

    private static IEnumerable<WireShape.Rule> Stated(JsonProperty member) => member.Name == "allOf"
        ? member.Value.EnumerateArray().SelectMany(further => further.EnumerateObject()).Select(Keyword).ToArray()
        : [Keyword(member)];

    private static WireShape.Rule Keyword(JsonProperty member) => new(member.Name, member.Value.GetRawText());
}
