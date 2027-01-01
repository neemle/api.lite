using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;

namespace Neemle.ApiLite.Tests;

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

    internal static IEnumerable<string> Spelt(RequestShape shape) =>
        shape.Fields.Select(field => field.Name + " " + field.Place + " " + (field.RestName ?? "*"));
}
