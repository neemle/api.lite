using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Neemle.ApiLite.Generator;

// The controller half of ApiGenerator's pipeline: the one read of each controller, the diagnostic of the bodies no
// generated validator checks, and the endpoint emission. ApiGenerator.Initialize calls these in this order, so the
// output registration order is the one the generator has always had.
internal static class ApiPipeline
{
    // The names of the steps that read the compilation for the endpoint emission: tracked so a test can see what they
    // hold, and that they do not run while the generators stand down.
    internal const string JsonContextStep = "ApiLiteApiJsonContext";
    internal const string AsmTokenStep = "ApiLiteApiAsmToken";
    internal const string ModelFreeStep = "ApiLiteApiModelFree";

    // One read of each controller: the endpoint model and, beside it, the bodies whose validation attributes no
    // generated validator checks. The second carries real source locations (a #pragma and an .editorconfig act
    // through a location's syntax tree), so it feeds its own output and never the endpoint emission.
    internal static IncrementalValuesProvider<ApiGenerator.ControllerRead> ReadControllers(
        IncrementalGeneratorInitializationContext context, IncrementalValueProvider<bool> standDown,
        IncrementalValueProvider<ModelDeclarations> declarations) =>
        context.SyntaxProvider
            .ForAttributeWithMetadataName("Neemle.ApiLite.ApiControllerAttribute",
                static (n, _) => n is ClassDeclarationSyntax,
                static (ctx, _) => (ClassDeclarationSyntax)ctx.TargetNode)
            .Combine(declarations.Combine(context.AnalyzerConfigOptionsProvider.Select(static (o, _) =>
                (Wire: OpenApiWireSettings.From(o.GlobalOptions),
                    List: ValidationOptions.From(ApiLiteBindings.From(o.GlobalOptions)).ListErrors))))
            .ReadNodesUnlessStoodDown(standDown, context.CompilationProvider, static (c, pair, cancellation) =>
                c.ReadDeclared<INamedTypeSymbol, ApiGenerator.ControllerRead>(pair.Left, cancellation,
                    s => ApiGenerator.ReadControllerAndUncheckedBodies(
                        s, pair.Right.Left, pair.Right.Right.Wire.In(c), pair.Right.Right.List)))
            .WithTrackingName(ApiGenerator.ReadStep)
            .Where(static x => x is not null)
            .Select(static (x, _) => x!);

    internal static void ReportUncheckedBodies(
        IncrementalGeneratorInitializationContext context, IncrementalValuesProvider<ApiGenerator.ControllerRead> read)
    {
        var uncheckedBodies = read
            .SelectMany(static (r, _) => (ImmutableArray<ApiGenerator.UncheckedBody>)r.UncheckedBodies)
            .Collect();
        context.RegisterApiLiteOutput(uncheckedBodies, static (spc, bodies) =>
        {
            foreach (var b in bodies)
                spc.ReportDiagnostic(Diagnostic.Create(
                    ApiGenerator.UncheckedBodyValidation, b.Where, b.Parameter, b.Action, b.Route, b.Type, b.Reason));
        });
    }

    internal const string ControllerAttribute = "Neemle.ApiLite.ApiControllerAttribute";

    internal static bool IsEmitted(INamedTypeSymbol type) =>
        type is { TypeKind: TypeKind.Class, IsRecord: false } && ApiGenerator.HasAttr(type, ControllerAttribute);

    // APILITE050: the controllers the generated endpoints cannot construct, each reported on its class.
    internal static readonly DiagnosticDescriptor UnconstructibleController = new(
        "APILITE050", "A controller has no public constructor",
        "Controller '{0}' declares no public instance constructor, so the generated endpoints cannot construct it and "
        + "none of its actions is mapped; declare a public constructor",
        "ApiLite", DiagnosticSeverity.Error, true);

    internal static void ReportUnconstructible(
        IncrementalGeneratorInitializationContext context, IncrementalValuesProvider<ApiGenerator.ControllerRead> read)
    {
        var unconstructible = read
            .Where(static r => r.Unconstructible is not null)
            .Select(static (r, _) => r.Unconstructible!)
            .Collect();
        context.RegisterApiLiteOutput(unconstructible, static (spc, controllers) =>
        {
            foreach (var c in controllers)
                spc.ReportDiagnostic(Diagnostic.Create(UnconstructibleController, c.Where, c.Type));
        });
    }

    // The endpoint models of the controllers that can be constructed.
    internal static IncrementalValueProvider<ImmutableArray<ApiGenerator.Controller>> Buildable(
        IncrementalValuesProvider<ApiGenerator.ControllerRead> read) =>
        read.Where(static r => r.Controller is not null).Select(static (r, _) => r.Controller!).Collect();

    internal static void EmitControllers(
        IncrementalGeneratorInitializationContext context, IncrementalValueProvider<bool> standDown,
        IncrementalValueProvider<ApiLiteBindings> bindings, IncrementalValueProvider<ModelDeclarations> declarations,
        IncrementalValueProvider<ImmutableArray<ApiGenerator.Controller>> controllers)
    {
        var jsonContext = context.CompilationProvider.ReadUnlessStoodDown(
            standDown, static (c, _) => ApiGenerator.FindJsonContext(c), (string?)null)
            .WithTrackingName(JsonContextStep);
        var asmToken = context.CompilationProvider.ReadUnlessStoodDown(
            standDown, static (c, _) => ApiGenerator.AsmToken(c), "")
            .WithTrackingName(AsmTokenStep);
        var modelFree = context.CompilationProvider.ReadUnlessStoodDown(
            standDown, static (c, _) => ApiGenerator.ReadModelFreePermissions(c), ImmutableArray<string>.Empty)
            .WithTrackingName(ModelFreeStep);

        context.RegisterApiLiteOutput(
            controllers.Combine(jsonContext).Combine(asmToken).Combine(modelFree).Combine(bindings)
                .Combine(declarations),
            static (spc, pair) => ApiGenerator.Emit(
                spc, pair.Left.Left.Left.Left.Left, pair.Left.Left.Left.Left.Right, pair.Left.Left.Left.Right,
                pair.Left.Left.Right, pair.Left.Right, pair.Right));
    }
}
