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
    internal const string NumberConverter = "System.Text.Json.Serialization.JsonNumberEnumConverter<TEnum>";
    private const string Factory = "System.Text.Json.Serialization.JsonConverterFactory";
    internal const string AnyEnum = "*";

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
        var converters = lists.Where(list => !list.IsNull).SelectMany(list => list.Values)
            .Select(listed => Lineage(listed.Value as INamedTypeSymbol).ToArray()).ToArray();
        return shape with
        {
            Listed = converters.SelectMany(Forms).ToImmutableArray(),
            OwnFactory = converters.Any(IsOwnFactory),
        };
    }

    private static IEnumerable<INamedTypeSymbol> Lineage(INamedTypeSymbol? converter)
    {
        for (var current = converter; current is not null; current = current.BaseType) yield return current;
    }

    private static IEnumerable<(string Type, string Form)> Forms(INamedTypeSymbol[] lineage)
    {
        foreach (var type in lineage)
            switch (type.OriginalDefinition.ToDisplayString())
            {
                case TypedConverter: yield return (Argument(type), ""); break;
                case OpenApiBodySchema.StringConverter: yield return (AnyEnum, "string"); break;
                case OpenApiBodySchema.StringConverter + "<TEnum>": yield return (Argument(type), "string"); break;
                case NumberConverter: yield return (Argument(type), "integer"); break;
            }
    }

    private static string Argument(INamedTypeSymbol converter) =>
        OpenApiBodySchema.Identity(converter.TypeArguments[0]);

    private static bool IsOwnFactory(INamedTypeSymbol[] lineage)
    {
        var names = lineage.Select(t => t.OriginalDefinition.ToDisplayString()).ToArray();
        return names.Contains(Factory) && !names.Any(name => name is OpenApiBodySchema.StringConverter
            or OpenApiBodySchema.StringConverter + "<TEnum>" or NumberConverter);
    }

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
        internal EquatableArray<(string Type, string Form)> Listed { get; init; } =
            EquatableArray<(string Type, string Form)>.Empty;

        internal bool OwnFactory { get; init; }
    }
}
