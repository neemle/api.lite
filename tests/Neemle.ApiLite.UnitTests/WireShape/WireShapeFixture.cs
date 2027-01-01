using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;

namespace Neemle.ApiLite.Tests;

// APIL-222: a controller of the given types and actions, read into a WireShape, and the shape spelt as short lines.
internal static class WireShapeFixture
{
    private const string Head = """
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Text.Json;
        using System.Text.Json.Serialization;
        using System.Threading;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        using Neemle.JsonLite;

        namespace Shapes
        {

        """;

    internal static CSharpCompilation Compile(string types, string actions) => GeneratorCompileHarness.Compile(
        "WireShapeFixture",
        Head + types + "\n[ApiController(\"wire\")]\npublic sealed class Actions\n{\n" + actions + "\n}\n}",
        McpGoldenReferences.All());

    internal static WireShape Read(
        CSharpCompilation compilation, string action, params (string Name, string Value)[] properties)
    {
        var controller = compilation.GetTypeByMetadataName("Shapes.Actions")!;
        var (method, operation) = OperationReader.Read(controller, ModelDeclarations.Read(compilation))
            .Single(read => read.Method.Name == action);
        var options = new BuildProperties(
            properties.ToDictionary(x => "build_property." + x.Name, x => x.Value)).GlobalOptions;
        return WireShape.Of(
            method, operation, compilation, OpenApiWireSettings.From(options), ApiLiteBindings.From(options));
    }

    internal static string Spelt(WireShape.Value value) => value.Form switch
    {
        WireShape.Form.List => "[" + Spelt(value.Element!) + "]",
        WireShape.Form.Map => "{" + Spelt(value.Element!) + "}",
        WireShape.Form.Object => "@" + Short(value.Type),
        WireShape.Form.Scalar => Short(value.Type),
        WireShape.Form.Enum => "enum " + Short(value.Type),
        WireShape.Form.Json => "json",
        _ => "refused",
    };

    internal static IEnumerable<string> Spelt(IEnumerable<WireShape.Message> messages) =>
        messages.Select(message => Short(message.Id) + ": "
            + string.Join(", ", message.Members.Select(member => member.Name + "=" + Spelt(member.Value))));

    private static string Short(string type) =>
        type.Replace("global::Shapes.", "", StringComparison.Ordinal)
            .Replace("global::System.", "", StringComparison.Ordinal);
}
