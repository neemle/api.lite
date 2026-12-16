using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class ConfiguredMapContainer
{
    private const string MarkerAttribute = "Neemle.ApiLite.McpConfiguredMapAttribute";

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
            p.GetAttributes().FirstOrDefault(a => a.ClassName() == MarkerAttribute) is { } marker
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
            refusal = $"'{where}' carries [McpConfiguredMap] and is {p.Type.ToDisplayString()}, which is not a "
                + "string-keyed map. The marker names ONE container whose keys the host's field configuration "
                + "supplies at request time; on a property that is not a container there is nothing left "
                + "unexpanded, and the surfaces would publish a run-time-configured promise over a value whose shape is "
                + "already fixed at build time. Mark the map, or drop the marker";
            return false;
        }

        var (element, _) = McpEnvelopeSchema.Unwrap(value);
        if (element.SpecialType == SpecialType.System_Object || McpEnvelopeSchema.Scalar(element) is not null)
            return true;

        if (verdict.ArrayValuesAllowed && FlatStringArray(element)) return true;

        refusal = $"'{where}' carries [McpConfiguredMap] over a map whose values are "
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
            if (!p.GetAttributes().Any(a => a.ClassName() == rival)) continue;
            refusal = $"'{where}' carries [McpConfiguredMap] AND [{Short(rival)}]. The marker publishes this "
                + "container's whole schema node, its description included, so the two are two statements "
                + "about one node and one would silently win. EVERY walk asks this question — the OpenAPI "
                + "fragment, the MCP outputSchema and the MCP inputSchema — so a declaration refused on one "
                + "surface is refused on all of them: a marked container legal for every one of the three is "
                + "the only kind there is, and a walk that asked on its own behalf would accept exactly what "
                + "its neighbours refuse. A container whose "
                + "keys are configured at run time has no second shape to state and no second sentence to carry: "
                + "keep the marker, or drop it and state the shape by hand";
            return false;
        }
        return true;
    }

    internal const int MaxDepth = 32;

    internal static bool Reachable(INamedTypeSymbol body, out string refusal)
    {
        refusal = "";
        return Buried(body, body.Name, 0, [], ref refusal);
    }

    private static bool Buried(
        INamedTypeSymbol type, string path, int depth, List<INamedTypeSymbol> seen, ref string refusal)
    {
        if (Settled(type, depth, seen)) return true;
        seen.Add(type);

        foreach (var p in type.GetMembers().OfType<IPropertySymbol>())
        {
            if (!WireMembers.IsRequestMember(p) || !WireMembers.GetterReachable(p)) continue;
            var where = path + "." + Casing.Camel(p.Name);

            if (depth > 0 && Marks(p) is not null)
            {
                refusal = $"'{where}' carries [McpConfiguredMap] below the top level of a request-body shape. "
                    + "The OpenAPI walk writes a configured-map container on a body type's OWN members only: a member "
                    + "of a nested type is written from its declared type. A marked container below the top level "
                    + "would therefore be DECLARED by the MCP schema and published here as a plain map, with no "
                    + "container node, no injection point and no refusal, so one declaration would publish two "
                    + "different contracts with nothing able to say so. Put the container on "
                    + "the body shape itself, or flatten the type that carries it";
                return false;
            }

            if (Beneath(p.Type) is { } nested && Descendable(nested)
                && !Buried(nested, where, depth + 1, seen, ref refusal))
                return false;
        }
        return true;
    }

    private static bool Settled(INamedTypeSymbol type, int depth, List<INamedTypeSymbol> seen) =>
        depth >= MaxDepth || seen.Count >= OpenApiBodySchema.MaxTypes
        || seen.Any(x => SymbolEqualityComparer.Default.Equals(x, type));

    internal const string DepthLimit =
        "the depth walk descends only into nested types DECLARED IN SOURCE, to 32 levels and 2000 distinct types, so a "
        + "marked container inside a nested type that comes from a referenced assembly, or lies beyond those limits, "
        + "is not seen and the disagreement it would publish is not refused";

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

    internal sealed record Parts(string Head, string Sentence)
    {
        internal string With(string prose) => Head + ",\"description\":" + McpEnvelopeSchema.Json(prose + " " + Sentence);
    }

    internal static string Node(Verdict verdict, bool typeCarriesNullability, string prose) =>
        Split(verdict, typeCarriesNullability).With(prose);

    internal static Parts Split(Verdict verdict, bool typeCarriesNullability)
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
        return new Parts("\"type\":" + typeToken + "," + values, sentence);
    }

    internal static string InjectionPoint(string schema, string container) =>
        "{\"schema\":" + McpEnvelopeSchema.Json(schema)
        + ",\"container\":" + McpEnvelopeSchema.Json(container)
        + ",\"pointer\":" + McpEnvelopeSchema.Json($"/components/schemas/{schema}/properties/{container}") + "}";

    private static string Short(string metadataName) =>
        metadataName.Substring(metadataName.LastIndexOf('.') + 1).Replace("Attribute", "");

}
