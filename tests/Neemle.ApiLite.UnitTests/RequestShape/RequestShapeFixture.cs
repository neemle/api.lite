using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;

namespace Neemle.ApiLite.Tests;

// APIL-269: an action of a compiled controller read into its RequestShape, and a field spelt as one short line.
internal static class RequestShapeFixture
{
    internal static RequestShape Read(CSharpCompilation compilation, string action)
    {
        var controller = compilation.GetTypeByMetadataName("Shapes.Actions")!;
        var declarations = ModelDeclarations.Read(compilation);
        var (method, operation) = OperationReader.Read(controller, declarations)
            .Single(read => read.Method.Name == action);
        var options = new BuildProperties(new Dictionary<string, string>()).GlobalOptions;
        var wire = WireShape.Of(
            method, operation, compilation, OpenApiWireSettings.From(options), ApiLiteBindings.From(options));
        return RequestShape.Of(operation, wire, declarations);
    }

    // The name the caller sends, the place it goes to and the REST name there; "*" is the whole body.
    internal static IEnumerable<string> Spelt(RequestShape shape) =>
        shape.Fields.Select(field => field.Name + " " + field.Place + " " + (field.RestName ?? "*"));
}
