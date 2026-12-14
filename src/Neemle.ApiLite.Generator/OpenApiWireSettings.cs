using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Neemle.JsonLite.Emit;

namespace Neemle.ApiLite.Generator;

internal sealed record OpenApiWireSettings(
    WireIgnore Ignore, EquatableArray<string> NameAttributes, EquatableArray<string> StringEnumAttributes,
    OpenApiWireSettings.JsonShape Shape)
{
    private const string ContextOptions = "System.Text.Json.Serialization.JsonSourceGenerationOptionsAttribute";
    private const string TypedConverter = "System.Text.Json.Serialization.JsonConverter<T>";

    internal bool SystemTextJson => Ignore.PerDeclaration;

    internal static OpenApiWireSettings From(AnalyzerConfigOptions options)
    {
        var bindings = ApiLiteBindings.From(options);
        if (!bindings.UsesJsonLite)
            return new OpenApiWireSettings(
                bindings.IgnoreNames, ImmutableArray.Create(JsonLiteEmitOptions.SystemTextJsonPropertyName),
                ImmutableArray<string>.Empty, new JsonShape(JsonKnownNamingPolicy.CamelCase, false, false));
        var codec = JsonLiteEmitOptions.FromBuildProperties(options);
        var naming = codec.Naming == JsonLiteNaming.AsDeclared
            ? JsonKnownNamingPolicy.Unspecified
            : JsonKnownNamingPolicy.CamelCase;
        return new OpenApiWireSettings(
            bindings.IgnoreNames, codec.NameAttributes, codec.StringEnumAttributes,
            new JsonShape(naming, codec.EnumStyle == JsonLiteEnumStyle.String, false));
    }

    internal OpenApiWireSettings In(Compilation compilation)
    {
        if (!SystemTextJson || ApiGenerator.FindJsonContext(compilation) is not { } name) return this;
        var declared = compilation.Assembly.GetTypeByMetadataName(name) is { } context
            ? context.GetAttributes().Where(a => a.ClassName() == ContextOptions).ToArray()
            : [];
        var web = declared.Any(a => a.ConstructorArguments is [{ Value: (int)JsonSerializerDefaults.Web }]);
        var named = declared.SelectMany(a => a.NamedArguments).ToLookup(a => a.Value.Kind == TypedConstantKind.Array);
        var stated = named[false].ToDictionary(a => a.Key, a => a.Value.Value);
        var naming = stated.GetValueOrDefault("PropertyNamingPolicy") is int policy and not 0
            ? (JsonKnownNamingPolicy)policy
            : web ? JsonKnownNamingPolicy.CamelCase : JsonKnownNamingPolicy.Unspecified;
        var shape = new JsonShape(
            naming, stated.GetValueOrDefault("UseStringEnumConverter") is true,
            stated.GetValueOrDefault("IncludeFields") is true);
        return this with { Shape = Listing(shape, named[true].Select(a => a.Value)) };
    }

    private static JsonShape Listing(JsonShape shape, IEnumerable<TypedConstant> lists)
    {
        var types = lists.Where(list => !list.IsNull).SelectMany(list => list.Values)
            .SelectMany(listed => Lineage(listed.Value as INamedTypeSymbol)).ToArray();
        return shape with
        {
            StringEnums = shape.StringEnums
                || types.Any(t => t.ToDisplayString() == OpenApiBodySchema.StringConverter),
            StringEnumTypes = Handled(types, OpenApiBodySchema.StringConverter + "<TEnum>"),
            ConvertedTypes = Handled(types, TypedConverter),
        };
    }

    private static IEnumerable<INamedTypeSymbol> Lineage(INamedTypeSymbol? converter)
    {
        for (var current = converter; current is not null; current = current.BaseType) yield return current;
    }

    private static ImmutableArray<string> Handled(IEnumerable<INamedTypeSymbol> types, string definition) =>
        types.Where(t => t.OriginalDefinition.ToDisplayString() == definition)
            .Select(t => OpenApiBodySchema.Identity(McpEnvelopeSchema.Unwrap(t.TypeArguments[0]).Target))
            .ToImmutableArray();

    internal string Named(string declared) => Shape.Naming switch
    {
        JsonKnownNamingPolicy.CamelCase => JsonNamingPolicy.CamelCase.ConvertName(declared),
        JsonKnownNamingPolicy.SnakeCaseLower => JsonNamingPolicy.SnakeCaseLower.ConvertName(declared),
        JsonKnownNamingPolicy.SnakeCaseUpper => JsonNamingPolicy.SnakeCaseUpper.ConvertName(declared),
        JsonKnownNamingPolicy.KebabCaseLower => JsonNamingPolicy.KebabCaseLower.ConvertName(declared),
        JsonKnownNamingPolicy.KebabCaseUpper => JsonNamingPolicy.KebabCaseUpper.ConvertName(declared),
        _ => declared,
    };

    internal sealed record JsonShape(JsonKnownNamingPolicy Naming, bool StringEnums, bool IncludeFields)
    {
        internal EquatableArray<string> StringEnumTypes { get; init; } = EquatableArray<string>.Empty;

        internal EquatableArray<string> ConvertedTypes { get; init; } = EquatableArray<string>.Empty;
    }
}
