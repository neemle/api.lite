using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Neemle.ApiLite.Generator;

public sealed partial class ProtocolGenerator
{
    internal const string NamesStep = "ApiLiteProtocolNames";

    private static void RegisterNames(
        IncrementalGeneratorInitializationContext context, IncrementalValueProvider<bool> standDown)
    {
        var settings = context.AnalyzerConfigOptionsProvider
            .Combine(DeclarationProvider.Read(context, standDown))
            .Select(static (pair, _) => new ProtocolOperationReader.Settings(
                ApiLiteBindings.From(pair.Left.GlobalOptions),
                OpenApiWireSettings.From(pair.Left.GlobalOptions), pair.Right));
        var grpc = Operations(context, standDown, settings, ProtocolOperationReader.GrpcOperation);
        var soap = Operations(context, standDown, settings, ProtocolOperationReader.SoapOperation);
        context.RegisterApiLiteOutput(grpc.Collect().Combine(soap.Collect()), static (spc, pair) =>
        {
            foreach (var diagnostic in ProtocolNameChecks.Of(pair.Left.Concat(pair.Right)))
                spc.ReportDiagnostic(diagnostic);
        });
    }

    private static IncrementalValuesProvider<ProtocolOperation> Operations(
        IncrementalGeneratorInitializationContext context, IncrementalValueProvider<bool> standDown,
        IncrementalValueProvider<ProtocolOperationReader.Settings> settings, ProtocolOperationReader.Marker marker) =>
        context.SyntaxProvider
            .ForAttributeWithMetadataName(marker.Action,
                static (n, _) => n is MethodDeclarationSyntax,
                static (ctx, _) => (MethodDeclarationSyntax)ctx.TargetNode)
            .Combine(settings)
            .ReadNodesUnlessStoodDown(standDown, context.CompilationProvider, (c, pair, cancellation) =>
                c.ReadDeclared<IMethodSymbol, ProtocolOperation?>(
                    pair.Left, cancellation,
                    method => ProtocolOperationReader.Read(method, marker, c, pair.Right)))
            .WithTrackingName(NamesStep)
            .Where(static x => x is not null)
            .Select(static (x, _) => x!);
}
