using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class ProtocolOperationReader
{
    private const string Answer = "Microsoft.AspNetCore.Http.IResult";
    private const string Stream = "System.Collections.Generic.IAsyncEnumerable<T>";

    private const string Answers =
        "it returns IResult, which only REST can answer; return Task<Outcome<T>> or remove the marker";

    private const string Streams =
        "it returns IAsyncEnumerable, which no protocol serves; return Task<Outcome<T>> or remove the marker";

    internal static readonly Marker GrpcOperation = new(
        ProtocolGenerator.GrpcMarker, "Neemle.ApiLite.GrpcServiceAttribute", ProtocolNames.Grpc);

    internal static readonly Marker SoapOperation = new(
        ProtocolGenerator.SoapMarker, "Neemle.ApiLite.SoapServiceAttribute", ProtocolNames.Soap);

    internal static ProtocolOperation? Read(
        IMethodSymbol marked, Marker marker, Compilation compilation, Settings settings)
    {
        var method = marked.PartialDefinitionPart ?? marked;
        if (!settings.Bindings.UsesJsonLite || !ApiPipeline.IsEmitted(method.ContainingType)) return null;
        var operation = OperationReader.Read(method.ContainingType, settings.Declarations)
            .Where(read => SymbolEqualityComparer.Default.Equals(read.Method, method))
            .Select(read => read.Operation)
            .FirstOrDefault();
        if (operation is null) return null;
        var shape = WireShape.Of(method, operation, compilation, settings.Wire, settings.Bindings);
        var attribute = Attribute(method, marker.Action)!;
        return new ProtocolOperation(
            marker.Protocol, Source(method, operation, shape, attribute),
            Service(method.ContainingType, marker, compilation), Given(attribute, 0, method.Name), shape);
    }

    private static ProtocolOperation.Source Source(
        IMethodSymbol method, Operation operation, WireShape shape, AttributeData attribute) => new(
        method.ContainingType.ToDisplayString() + "." + method.Name, method.ToDisplayString(),
        [.. operation.Parameters
            .Where(p => p.Role is ParameterRole.Route or ParameterRole.Query)
            .Select(p => p.Name)],
        [.. Refusals(method, operation, shape)], DeclarationLocation.Of(attribute));

    private static ProtocolOperation.Service Service(
        INamedTypeSymbol controller, Marker marker, Compilation compilation)
    {
        var attribute = Attribute(controller, marker.Service);
        var name = Given(attribute, 1, ProtocolNames.Service(controller.Name));
        var package = ProtocolNames.Package(compilation.Assembly.Name);
        var space = marker.Protocol == ProtocolNames.Grpc ? package : ProtocolNames.SoapNamespace(package, name);
        return new ProtocolOperation.Service(controller.ToDisplayString(), name, Given(attribute, 0, space));
    }

    private static AttributeData? Attribute(ISymbol symbol, string name) =>
        symbol.GetAttributes().FirstOrDefault(a => a.MetadataClassName() == name);

    private static string Given(AttributeData? attribute, int position, string fallback) =>
        attribute?.ConstructorArguments.Select(a => a.Value as string).ElementAtOrDefault(position)
            is { Length: > 0 } given
            ? given
            : fallback;

    private static IEnumerable<string> Refusals(IMethodSymbol method, Operation operation, WireShape shape)
    {
        var returned = Awaited(method.ReturnType);
        if (Is(returned, Answer)) yield return Answers;
        if (Is(returned, Stream)) yield return Streams;
        foreach (var parameter in operation.Parameters.Where(p => p.Role == ParameterRole.Context))
            yield return "it takes the HttpContext parameter '" + parameter.Name
                + "', which only a REST request has; remove the parameter or the marker";
        foreach (var reason in shape.Reasons)
            yield return "REST's JSON codec cannot read a type of it, at " + reason
                + "; change that type or remove the marker";
    }

    private static ITypeSymbol Awaited(ITypeSymbol returned) =>
        returned is INamedTypeSymbol { TypeArguments.Length: 1 } task
        && task.ConstructedFrom.ToDisplayString()
            is "System.Threading.Tasks.Task<TResult>" or "System.Threading.Tasks.ValueTask<TResult>"
            ? task.TypeArguments[0]
            : returned;

    private static bool Is(ITypeSymbol type, string contract) =>
        type.AllInterfaces.Cast<ITypeSymbol>().Prepend(type)
            .Any(one => one.OriginalDefinition.ToDisplayString() == contract);

    internal sealed record Marker(string Action, string Service, string Protocol);

    internal sealed record Settings(
        ApiLiteBindings Bindings, OpenApiWireSettings Wire, ModelDeclarations Declarations);
}
