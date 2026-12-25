using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

// The event types the build declares: every type that carries [McpEvent], in this compilation and in the assemblies
// that reference the library, as tools are scanned. The one reader of the attribute and of the access beside it.
internal static class McpEventDeclarations
{
    internal const string Attribute = "Neemle.ApiLite.McpEventAttribute";

    // The inputSchema of a type that names no Arguments: an object with no member.
    internal const string NoArguments = """{"type":"object","required":[],"properties":{}}""";

    // Permission null is "any signed-in caller".
    internal sealed record Access(string? Permission);

    // Json is null when the schema walk cannot describe the type, and Reason says why.
    internal sealed record Schema(string? Json, string Reason);

    internal sealed record Declared(
        INamedTypeSymbol Type, string? Name, string? Description, int Delivery, Access? Access, Schema Input,
        Schema Payload);

    internal static bool Carries(INamedTypeSymbol type) => ApiGenerator.HasAttr(type, Attribute);

    // In the order of the declared names, then of the type names, so the emitted text does not depend on the walk.
    internal static IReadOnlyList<Declared> Read(Compilation c, ApiLiteBindings b)
    {
        var models = new Dictionary<SyntaxTree, SemanticModel>();
        var settings = new McpSchemaSettings(MapProse.Read(c, MapProse.McpKey), b.IgnoreNames);
        return McpToolGenerator.Scanned(c)
            .SelectMany(a => RemovedAuthorizerMember.Types(a.GlobalNamespace))
            .Where(Carries)
            .Select(type => Declaration(c, models, settings, type))
            .OrderBy(d => d.Name, StringComparer.Ordinal)
            .ThenBy(d => d.Type.ToDisplayString(), StringComparer.Ordinal)
            .ToList();
    }

    private static Declared Declaration(
        Compilation c, Dictionary<SyntaxTree, SemanticModel> models, McpSchemaSettings settings, INamedTypeSymbol type)
    {
        var attribute = type.GetAttributes().First(x => x.ClassName() == Attribute);
        var named = attribute.NamedArguments.ToDictionary(n => n.Key, n => n.Value.Value, StringComparer.Ordinal);
        var description = named.TryGetValue("Description", out var text) ? text as string : "";
        named.TryGetValue("Delivery", out var modes);
        named.TryGetValue("Arguments", out var arguments);
        return new Declared(
            type, attribute.ConstructorArguments.FirstOrDefault().Value as string, description,
            modes is int delivery ? delivery : 0, AccessOf(type),
            arguments is ITypeSymbol input ? Derive(c, models, settings, input) : new Schema(NoArguments, ""),
            Derive(c, models, settings, type));
    }

    // Read from the event type itself. An [Authorize] that carries an argument states a rule this reader does not know,
    // so the type has no access, whatever stands beside it. Else a permission first, else a plain [Authorize].
    private static Access? AccessOf(INamedTypeSymbol type)
    {
        var authorized = type.GetAttributes().Where(x => x.ClassName() == ActionSecurity.AuthorizeAttribute).ToList();
        if (authorized.Any(x => x.ConstructorArguments.Length + x.NamedArguments.Length > 0)) return null;
        if (ApiGenerator.HasAttr(type, ActionSecurity.PermissionAttribute))
            return new Access(ApiGenerator.AttrArg(type, ActionSecurity.PermissionAttribute) ?? "");
        return authorized.Count > 0 ? new Access(null) : null;
    }

    // The schema walk of the tools, so an event type and an [McpEnvelope] with the same members publish one text.
    private static Schema Derive(
        Compilation c, Dictionary<SyntaxTree, SemanticModel> models, McpSchemaSettings settings, ITypeSymbol type)
    {
        if (type is not INamedTypeSymbol { IsUnboundGenericType: false } described)
            return new Schema(null, $"'{type.ToDisplayString()}' is not a class or a record");
        return McpEnvelopeSchema.Build(c, models, settings, described, out var reason) is { } schema
            ? new Schema("{" + schema + "}", reason)
            : new Schema(null, reason);
    }
}
