using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Neemle.ApiLite.Generator;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Tests;

internal sealed class ProtocolRegistrationProbe : IIncrementalGenerator
{
    internal const string ReadStep = "ProtocolRegistrationProbeRead";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var standDown = context.Flag();
        var project = context.CompilationProvider
            .Combine(context.AnalyzerConfigOptionsProvider)
            .Combine(DeclarationProvider.Read(context, standDown))
            .Select(static (x, _) => ProjectOf(x.Left.Left, x.Left.Right.GlobalOptions, x.Right));
        Register(context, standDown, project, Wire("Grpc", ProtocolGenerator.GrpcMarker));
        Register(context, standDown, project, Wire("Soap", ProtocolGenerator.SoapMarker));
    }

    private static ProtocolRegistrationEmit.Project ProjectOf(
        Compilation compilation, AnalyzerConfigOptions options, ModelDeclarations declarations) =>
        new(ApiGenerator.AsmToken(compilation), compilation.AssemblyName ?? "App",
            ApiLiteBindings.From(options).AdmissionStage, declarations);

    private static void Register(
        IncrementalGeneratorInitializationContext context, IncrementalValueProvider<bool> standDown,
        IncrementalValueProvider<ProtocolRegistrationEmit.Project> project,
        (ProtocolRegistrationEmit.Protocol Protocol, string Marker) wire)
    {
        var read = context.SyntaxProvider
            .ForAttributeWithMetadataName(wire.Marker,
                static (n, _) => n is MethodDeclarationSyntax,
                static (ctx, _) => (MethodDeclarationSyntax)ctx.TargetNode)
            .Combine(project)
            .ReadNodesUnlessStoodDown(standDown, context.CompilationProvider, static (c, pair, cancellation) =>
                c.ReadDeclared<IMethodSymbol, RegistrationGenerator.Seam>(
                    pair.Left, cancellation,
                    method => ProtocolRegistrationEmit.Read(method, pair.Right.Declarations)!))
            .WithTrackingName(wire.Protocol.Surface + ReadStep);
        context.RegisterSourceOutput(read.Collect().Combine(project), (spc, pair) =>
            ProtocolRegistrationEmit.Add(spc, pair.Right, wire.Protocol, pair.Left));
    }

    private static (ProtocolRegistrationEmit.Protocol Protocol, string Marker) Wire(string surface, string marker) => (
        new ProtocolRegistrationEmit.Protocol(
            surface,
            Lambda("options", Cs.Id("options").Member(surface).Member("Enabled")),
            Lambda("options", McpToolEmit.ArrayOf(Cs.Type<string>(), Cs.Literal("/" + surface))),
            Lambda("mapping", Cs.Id("mapping").Member("Endpoints").Member("ToString").Call())),
        marker);

    private static CsExpression Lambda(string parameter, CsExpression body) =>
        Cs.Lambda(body, Cs.LambdaParameter(parameter)) with { IsStatic = true };
}
