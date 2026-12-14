using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Neemle.ApiLite.Generator;

internal static class InertToolParameters
{
    internal static void Register(
        IncrementalGeneratorInitializationContext context, IncrementalValueProvider<bool> standDown)
    {
        var found = context.SyntaxProvider
            .ForAttributeWithMetadataName(McpToolGenerator.ToolAttribute,
                static (n, _) => n is MethodDeclarationSyntax,
                static (ctx, _) => (MethodDeclarationSyntax)ctx.TargetNode)
            .ReadNodesUnlessStoodDown(standDown, context.CompilationProvider, static (c, node, cancellation) =>
                c.ReadDeclared<IMethodSymbol, Tool>(node, cancellation, Read))
            .WithTrackingName(ApiGenerator.ToolParameterStep)
            .Where(static x => x is not null)
            .SelectMany(static (x, _) => (ImmutableArray<Inert>)x!.Parameters)
            .Collect();

        context.RegisterApiLiteOutput(found, static (spc, parameters) =>
        {
            foreach (var p in parameters)
                spc.ReportDiagnostic(Diagnostic.Create(
                    ApiGenerator.InertParameterValidation, p.Where, p.Parameter, p.Method, p.Route));
        });
    }

    private static Tool Read(IMethodSymbol method)
    {
        var route = "tools/call " + ApiGenerator.AttrArg(method, McpToolGenerator.ToolAttribute);
        IEnumerable<Inert> inert = ReadByRest(method.PartialDefinitionPart ?? method)
            ? []
            : method.Parameters.Where(ApiGenerator.HasInertParameterValidation)
                .Select(p => new Inert(p.Locations[0], p.Name, method.Name, route));
        return new Tool(inert.ToImmutableArray());
    }

    private static bool ReadByRest(IMethodSymbol method) =>
        method.ContainingType is { TypeKind: TypeKind.Class, IsRecord: false } type
        && ApiGenerator.HasAttr(type, "Neemle.ApiLite.ApiControllerAttribute")
        && ApiGenerator.PublicConstructor(type) is not null
        && ApiGenerator.VerbActions(type)
            .Any(action => SymbolEqualityComparer.Default.Equals(action.Method, method));

    private sealed record Tool(EquatableArray<Inert> Parameters);

    private sealed record Inert(Location Where, string Parameter, string Method, string Route);
}
