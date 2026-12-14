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
        var stated = declared.SelectMany(a => a.NamedArguments).ToDictionary(a => a.Key, a => a.Value.Value);
        var naming = stated.GetValueOrDefault("PropertyNamingPolicy") is int policy and not 0
            ? (JsonKnownNamingPolicy)policy
            : web ? JsonKnownNamingPolicy.CamelCase : JsonKnownNamingPolicy.Unspecified;
        return this with
        {
            Shape = new JsonShape(
                naming, stated.GetValueOrDefault("UseStringEnumConverter") is true,
                stated.GetValueOrDefault("IncludeFields") is true),
        };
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

    internal sealed record JsonShape(JsonKnownNamingPolicy Naming, bool StringEnums, bool IncludeFields);
}
