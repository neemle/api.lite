using System.Collections.Immutable;
using Microsoft.CodeAnalysis.Diagnostics;
using Neemle.JsonLite.Emit;

namespace Neemle.ApiLite.Generator;

internal sealed record OpenApiWireSettings(
    WireIgnore Ignore, EquatableArray<string> NameAttributes, EquatableArray<string> StringEnumAttributes,
    bool AsDeclared, bool StringEnums)
{
    internal static OpenApiWireSettings From(AnalyzerConfigOptions options)
    {
        var bindings = ApiLiteBindings.From(options);
        if (!bindings.UsesJsonLite)
            return new OpenApiWireSettings(
                bindings.IgnoreNames, ImmutableArray.Create(JsonLiteEmitOptions.SystemTextJsonPropertyName),
                ImmutableArray<string>.Empty, false, false);
        var codec = JsonLiteEmitOptions.FromBuildProperties(options);
        return new OpenApiWireSettings(
            bindings.IgnoreNames, codec.NameAttributes, codec.StringEnumAttributes,
            codec.Naming == JsonLiteNaming.AsDeclared, codec.EnumStyle == JsonLiteEnumStyle.String);
    }
}
