using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Neemle.ApiLite.Generator;

// McpToolGenerator's check that a [McpSchemaConst] property returns what its attribute states.
internal static class McpConstantStage
{
    internal static void Register(IncrementalGeneratorInitializationContext context)
    {
        // The first stage yields only the property's declaration node: a GeneratorAttributeSyntaxContext holds the
        // semantic model of its tree, and a node read by the pipeline must not keep one alive.
        var constants = context.SyntaxProvider
            .ForAttributeWithMetadataName(McpEnvelopeSchema.ConstAttribute,
                static (n, _) => n is PropertyDeclarationSyntax,
                static (ctx, _) => (PropertyDeclarationSyntax)ctx.TargetNode)
            .ReadNodesUnlessStoodDown(context.Flag(), context.CompilationProvider, static (c, node, cancellation) =>
                c.DeclaredSymbol<IPropertySymbol>(node, cancellation) is { } property
                    ? McpEnvelopeSchema.Disagreement(
                        c.GetSemanticModel(node.SyntaxTree), property, property.GetAttributes(), node)
                    : null)
            .WithTrackingName(McpToolGenerator.ConstantStep)
            .Where(static x => x is not null);

        context.RegisterApiLiteOutput(constants,
            static (spc, reason) =>
                spc.ReportDiagnostic(Diagnostic.Create(McpToolGenerator.ConstantStatedTwice, null, reason)));
    }
}
