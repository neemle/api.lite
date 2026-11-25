using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.Api.Lite.Generator;

internal static class ProjectShapedContainer
{
    private const string MarkerAttribute = "Neemle.Api.Lite.McpProjectShapedAttribute";

    private const string ObjectType = "\"object\"";

    private const string NullableObjectType = "[\"object\",\"null\"]";

    internal const string ScalarValues =
        "\"additionalProperties\":{\"type\":[\"string\",\"number\",\"boolean\",\"null\"]}";

    internal const string ScalarOrArrayValues =
        "\"additionalProperties\":{\"type\":[\"string\",\"number\",\"boolean\",\"null\",\"array\"],"
        + "\"items\":{\"type\":\"string\"}}";

    internal const string ScalarOrObjectValues =
        "\"additionalProperties\":{\"type\":[\"string\",\"number\",\"boolean\",\"null\",\"object\"],"
        + "\"additionalProperties\":{\"type\":[\"string\",\"number\",\"boolean\"]}}";

    internal const string ScalarArrayOrObjectValues =
        "\"additionalProperties\":{\"type\":[\"string\",\"number\",\"boolean\",\"null\",\"array\",\"object\"],"
        + "\"items\":{\"type\":\"string\"},"
        + "\"additionalProperties\":{\"type\":[\"string\",\"number\",\"boolean\"]}}";

    internal const string ScalarValuesSentence =
        "Values are scalars: string, number, boolean, or null for unset.";

    internal const string ScalarOrArrayValuesSentence =
        "Values are scalars — string, number, boolean, or null for unset — or a flat array of strings for a "
        + "key whose configured type is a string array.";

    internal const string ScalarOrObjectValuesSentence =
        "Values are scalars — string, number, boolean, or null for unset — or an object of scalar members for a "
        + "key whose configured type is an object.";

    internal const string ScalarArrayOrObjectValuesSentence =
        "Values are scalars — string, number, boolean, or null for unset — or a flat array of strings for a "
        + "key whose configured type is a string array, or an object of scalar members for a key whose "
        + "configured type is an object.";

    private const string ArrayValuesArgument = "AllowsStringArrayValues";

    private const string ObjectValuesArgument = "AllowsObjectValues";

    internal const string McpProse =
        "Configured per project. The keys of this object are the fields this project configures for this "
        + "entity's type, so this schema declares the container and does not enumerate it: this schema is a "
        + "build-time walk over a C# record, and a project's configured fields are rows rather than declared "
        + "properties, so no walk can list them. Read the legal keys, each key's type and whether each is "
        + "required from rules.describe_project, which is the channel that carries this half of the contract.";

    internal const string OpenApiProse =
        "Configured per project. The keys of this object are the fields this project configures for this "
        + "entity's type, and this document is generated at build time for no one project, so it declares the "
        + "container and does not enumerate it. The expansion into named properties belongs to the per-project "
        + "OpenAPI document; describing the container unexpanded here is what stops this document implying the "
        + "unexpanded form is the whole contract.";

    internal sealed class Verdict
    {
        private Verdict(IPropertySymbol property, bool arrayValuesAllowed, bool objectValuesAllowed)
        {
            Property = property;
            ArrayValuesAllowed = arrayValuesAllowed;
            ObjectValuesAllowed = objectValuesAllowed;
        }

        internal IPropertySymbol Property { get; }

        internal bool ArrayValuesAllowed { get; }

        internal bool ObjectValuesAllowed { get; }

        internal static Verdict? Ask(IPropertySymbol p) =>
            p.GetAttributes().FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == MarkerAttribute) is { } marker
                ? new Verdict(
                    p,
                    marker.NamedArguments.Any(n => n.Key == ArrayValuesArgument && n.Value.Value is true),
                    marker.NamedArguments.Any(n => n.Key == ObjectValuesArgument && n.Value.Value is true))
                : null;
    }

    internal static Verdict? Marks(IPropertySymbol p) => Verdict.Ask(p);

    internal static bool Declarable(Verdict verdict, string where, out string refusal)
    {
        refusal = "";
        var p = verdict.Property;
        var (target, _) = McpEnvelopeSchema.Unwrap(p.Type);

        if (McpEnvelopeSchema.MapValue(target) is not { } value)
        {
            refusal = $"'{where}' carries [McpProjectShaped] and is {p.Type.ToDisplayString()}, which is not a "
                + "string-keyed map. The marker names ONE container whose contents the project's field registry "
                + "describes at request time; on a property that is not a container there is nothing left "
                + "unexpanded, and the surfaces would publish a per-project promise over a value whose shape is "
                + "already fixed at build time. Mark the map, or drop the marker";
            return false;
        }

        var (element, _) = McpEnvelopeSchema.Unwrap(value);
        if (element.SpecialType == SpecialType.System_Object || McpEnvelopeSchema.Scalar(element) is not null)
            return true;

        if (verdict.ArrayValuesAllowed && FlatStringArray(element)) return true;

        refusal = $"'{where}' carries [McpProjectShaped] over a map whose values are "
            + $"{value.ToDisplayString()}. A configured field's value is a scalar — string, number, boolean, "
            + "or null for unset"
            + (verdict.ArrayValuesAllowed
                ? ", or — this container explicitly opts in — a flat array of strings"
                : "")
            + " — and the schema published for this container says exactly that, so a map "
            + "of any other value type would publish scalars while the serializer writes "
            + $"{value.ToDisplayString()}. Declare the map with object or a scalar value type"
            + (verdict.ArrayValuesAllowed ? ", or a flat string array" : "")
            + ", or drop the marker";
        return false;
    }

    private static bool FlatStringArray(ITypeSymbol value) =>
        McpEnvelopeSchema.Element(value) is { } item
        && McpEnvelopeSchema.Unwrap(item).Target.SpecialType == SpecialType.System_String;

    internal static bool Alone(Verdict verdict, string where, out string refusal)
    {
        refusal = "";
        var p = verdict.Property;
        foreach (var rival in new[] { McpEnvelopeSchema.FragmentAttribute, McpEnvelopeSchema.ProseAttribute })
        {
            if (!p.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == rival)) continue;
            refusal = $"'{where}' carries [McpProjectShaped] AND [{Short(rival)}]. The marker publishes this "
                + "container's whole schema node, its description included, so the two are two statements "
                + "about one node and one would silently win. EVERY walk asks this question — the OpenAPI "
                + "fragment, the MCP outputSchema and the MCP inputSchema — so a declaration refused on one "
                + "surface is refused on all of them: a marked container legal for every one of the three is "
                + "the only kind there is, and a walk that asked on its own behalf would accept exactly what "
                + "its neighbours refuse. A container whose "
                + "contents vary per project has no second shape to state and no second sentence to carry: "
                + "keep the marker, or drop it and state the shape by hand";
            return false;
        }
        return true;
    }

    internal static bool Reachable(INamedTypeSymbol body, out string refusal)
    {
        refusal = "";
        return Buried(body, body.Name, 0, [], ref refusal);
    }

    private static bool Buried(
        INamedTypeSymbol type, string path, int depth, List<INamedTypeSymbol> seen, ref string refusal)
    {
        if (seen.Any(x => SymbolEqualityComparer.Default.Equals(x, type))) return true;
        seen.Add(type);

        foreach (var p in type.GetMembers().OfType<IPropertySymbol>())
        {
            if (p.IsStatic || p.GetMethod is null || p.DeclaredAccessibility != Accessibility.Public) continue;
            var where = path + "." + Camel(p.Name);

            if (depth > 0 && Marks(p) is not null)
            {
                refusal = $"'{where}' carries [McpProjectShaped] below the top level of a request-body shape. "
                    + "The OpenAPI walk describes a body type's OWN properties and descends into none of them, "
                    + "so a nested record is emitted in this fragment as a plain string. A marked container "
                    + "below the top level would therefore be DECLARED by the MCP schema and emitted as a "
                    + "string here — no container node, no injection point, no refusal — so one declaration "
                    + "would publish two different contracts with nothing able to say so. Put the container on "
                    + "the body shape itself, or flatten the type that carries it";
                return false;
            }

            if (Beneath(p.Type) is { } nested && Descendable(nested)
                && !Buried(nested, where, depth + 1, seen, ref refusal))
                return false;
        }
        return true;
    }

    internal const string DepthLimit =
        "the depth walk descends only into nested types DECLARED IN SOURCE, so a marked container inside "
        + "a nested type that comes from a referenced assembly is not seen and the disagreement it would "
        + "publish is not refused";

    private static bool Descendable(INamedTypeSymbol nested) => nested.DeclaringSyntaxReferences.Length > 0;

    private static INamedTypeSymbol? Beneath(ITypeSymbol type)
    {
        var (target, _) = McpEnvelopeSchema.Unwrap(type);
        if (McpEnvelopeSchema.Element(target) is { } element) target = McpEnvelopeSchema.Unwrap(element).Target;
        else if (McpEnvelopeSchema.MapValue(target) is { } value) target = McpEnvelopeSchema.Unwrap(value).Target;
        return target is INamedTypeSymbol named
            && named.TypeKind is TypeKind.Class or TypeKind.Struct
            && McpEnvelopeSchema.Scalar(named) is null
            ? named
            : null;
    }

    internal static string Node(Verdict verdict, bool typeCarriesNullability, string prose)
    {
        var typeToken = typeCarriesNullability && McpEnvelopeSchema.Unwrap(verdict.Property.Type).Nullable
            ? NullableObjectType
            : ObjectType;
        var (values, sentence) = (verdict.ArrayValuesAllowed, verdict.ObjectValuesAllowed) switch
        {
            (false, false) => (ScalarValues, ScalarValuesSentence),
            (true, false) => (ScalarOrArrayValues, ScalarOrArrayValuesSentence),
            (false, true) => (ScalarOrObjectValues, ScalarOrObjectValuesSentence),
            (true, true) => (ScalarArrayOrObjectValues, ScalarArrayOrObjectValuesSentence),
        };
        return "\"type\":" + typeToken + "," + values
            + ",\"description\":" + McpEnvelopeSchema.Json(prose + " " + sentence);
    }

    internal static string InjectionPoint(string schema, string container) =>
        "{\"schema\":" + McpEnvelopeSchema.Json(schema)
        + ",\"container\":" + McpEnvelopeSchema.Json(container)
        + ",\"pointer\":" + McpEnvelopeSchema.Json($"/components/schemas/{schema}/properties/{container}") + "}";

    private static string Short(string metadataName) =>
        metadataName.Substring(metadataName.LastIndexOf('.') + 1).Replace("Attribute", "");

    private static string Camel(string name) =>
        name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name.Substring(1);
}
