using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Neemle.ApiLite.Generator;

[Generator]
public sealed partial class ProtocolGenerator : IIncrementalGenerator
{
    internal const string GrpcMarker = "Neemle.ApiLite.GrpcAttribute";
    internal const string SoapMarker = "Neemle.ApiLite.SoapAttribute";

    internal const string ReadStep = "ApiLiteProtocolRead";

    private const string NoVerb =
        "it carries no [Get], [Post], [Put] or [Delete], so it is no REST action; add the verb or remove the marker";

    private const string NoController =
        "REST maps no action of its class, which needs [ApiController] and is no record; declare the action in such a "
        + "class or remove the marker";

    private const string Stj =
        "ApiLiteJson is stj and a protocol needs the json.lite path; remove the ApiLiteJson property or the marker";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var standDown = context.Flag();
        var bindings = context.AnalyzerConfigOptionsProvider.Select(
            static (o, _) => ApiLiteBindings.From(o.GlobalOptions));
        var wire = context.AnalyzerConfigOptionsProvider.Select(
            static (o, _) => OpenApiWireSettings.From(o.GlobalOptions));
        var settings = bindings.Combine(DeclarationProvider.Read(context, standDown)).Combine(wire).Select(
            static (pair, _) => new OperationCallReader.Settings(pair.Left.Left, pair.Left.Right, pair.Right));
        var grpc = Read(context, standDown, settings, GrpcMarker, "gRPC");
        var soap = Read(context, standDown, settings, SoapMarker, "SOAP");
        RegisterGrpc(context, grpc);
        RegisterSoap(context, soap);
        RegisterOperationCalls(context, settings, grpc, soap);
        RegisterNames(context, standDown);
    }

    static partial void RegisterGrpc(
        IncrementalGeneratorInitializationContext context, IncrementalValuesProvider<MarkedAction> actions);

    static partial void RegisterSoap(
        IncrementalGeneratorInitializationContext context, IncrementalValuesProvider<MarkedAction> actions);

    internal static bool Marks(Compilation compilation) =>
        compilation.SyntaxTrees.Any(tree =>
            tree.GetRoot()
                .DescendantNodes(static n =>
                    n is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax or TypeDeclarationSyntax)
                .OfType<MethodDeclarationSyntax>()
                .Where(static method => method.AttributeLists.Count > 0)
                .Any(method => compilation.GetSemanticModel(tree).GetDeclaredSymbol(method)!.GetAttributes()
                    .Any(a => a.MetadataClassName() is GrpcMarker or SoapMarker)));

    private static IncrementalValuesProvider<MarkedAction> Read(
        IncrementalGeneratorInitializationContext context, IncrementalValueProvider<bool> standDown,
        IncrementalValueProvider<OperationCallReader.Settings> settings, string marker, string protocol)
    {
        var read = context.SyntaxProvider
            .ForAttributeWithMetadataName(marker,
                static (n, _) => n is MethodDeclarationSyntax,
                static (ctx, _) => (MethodDeclarationSyntax)ctx.TargetNode)
            .Combine(settings)
            .ReadNodesUnlessStoodDown(standDown, context.CompilationProvider, (c, pair, cancellation) =>
                c.ReadDeclared<IMethodSymbol, MarkedAction>(
                    pair.Left, cancellation, method => Of(method, marker, protocol, c, pair.Right)))
            .WithTrackingName(ReadStep)
            .Where(static x => x is not null)
            .Select(static (x, _) => x!);

        context.RegisterApiLiteOutput(read.Collect(), static (spc, actions) =>
        {
            foreach (var action in actions)
            foreach (var reason in action.Refusals)
                spc.ReportDiagnostic(ProtocolDiagnostics.Refusal(action.Site!, action.Name, action.Protocol, reason));
        });
        return read;
    }

    private static MarkedAction Of(
        IMethodSymbol method, string marker, string protocol, Compilation compilation,
        OperationCallReader.Settings settings)
    {
        var refusals = new List<string>();
        if (!method.GetAttributes().Any(a => OperationReader.VerbOf(a) is not null))
            refusals.Add(NoVerb);
        else if (!ApiPipeline.IsEmitted(method.ContainingType))
            refusals.Add(NoController);
        if (!settings.Bindings.UsesJsonLite) refusals.Add(Stj);
        var reading = refusals.Count == 0 ? OperationCallReader.Read(method, compilation, settings) : null;
        if (reading?.Refusal is { } reason) refusals.Add(reason);
        var site = refusals.Count == 0
            ? null
            : DeclarationLocation.Of(method.GetAttributes().First(a => a.MetadataClassName() == marker));
        return new MarkedAction(
            method.ContainingType.ToDisplayString() + "." + method.Name, protocol, [.. refusals], site, reading?.Call);
    }

    internal sealed record MarkedAction(
        string Name, string Protocol, EquatableArray<string> Refusals, DeclarationLocation? Site,
        OperationCallModel? Call);
}
