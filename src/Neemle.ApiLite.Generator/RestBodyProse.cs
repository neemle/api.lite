using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Neemle.ApiLite.Generator;

// [ApiParam] on a body property has one reader, the MCP wrapper. Where no type carries [McpToolHost] there is no
// wrapper, so a constraint that no validation attribute of the member states is neither checked nor reported by it: it
// is reported here, for the body of a REST action.
internal static class RestBodyProse
{
    internal static void Register(
        IncrementalGeneratorInitializationContext context, IncrementalValueProvider<bool> standDown)
    {
        var hosted = context.SyntaxProvider
            .ForAttributeWithMetadataName(McpToolGenerator.HostAttribute,
                static (node, _) => node is ClassDeclarationSyntax,
                static (_, _) => true)
            .Collect()
            .Select(static (hosts, _) => hosts.Length > 0);
        var unread = context.SyntaxProvider
            .ForAttributeWithMetadataName(ApiPipeline.ControllerAttribute,
                static (node, _) => node is ClassDeclarationSyntax,
                static (ctx, _) => (ClassDeclarationSyntax)ctx.TargetNode)
            .ReadNodesUnlessStoodDown(standDown, context.CompilationProvider, static (c, node, cancellation) =>
                c.ReadDeclared<INamedTypeSymbol, Unread>(node, cancellation, Read))
            .Where(static x => x is not null)
            .Collect();

        context.RegisterApiLiteOutput(unread.Combine(hosted), static (spc, pair) =>
        {
            if (pair.Right || pair.Left.Length >= 0) return;
            foreach (var member in pair.Left.SelectMany(x => x!.Members).Distinct())
                spc.ReportDiagnostic(Diagnostic.Create(
                    McpToolGenerator.ProseNeverPublished, member.At.Where(), member.Type, member.Name));
        });
    }

    private static Unread Read(INamedTypeSymbol controller) =>
        new([.. ApiGenerator.VerbActions(controller)
            .SelectMany(action => action.Method.Parameters
                .Where(p => ParameterRoles.Of(p, action.Tokens) == ParameterRole.Body))
            .SelectMany(p => Members(p.Type))]);

    // The properties of a body type, inherited ones included, that carry a constraint with no twin. A declaration that a
    // more derived type overrides is judged by the rules of the most derived property, which include its own.
    private static IEnumerable<Member> Members(ITypeSymbol body)
    {
        var type = body.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
            ? ((INamedTypeSymbol)body).TypeArguments[0]
            : body;
        var overriding = new Dictionary<IPropertySymbol, IPropertySymbol>(SymbolEqualityComparer.Default);
        for (var current = type as INamedTypeSymbol; current is not null; current = current.BaseType)
            foreach (var property in current.GetMembers().OfType<IPropertySymbol>())
            {
                var derived = overriding.TryGetValue(property, out var above) ? above : property;
                if (property.OverriddenProperty is { } overridden) overriding[overridden] = derived;
                if (ApiParams.Read(property) is { HasConstraint: true } doc
                    && ValidationApiParamConflicts.Compare(derived, doc, ValidationKinds.All).Untwinned)
                    yield return new Member(
                        // Without the annotation of the parameter: T and T? are one declaration.
                        current.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString(), property.Name,
                        ValidationGenerator.Place.Of(property.Locations.FirstOrDefault()));
            }
    }

    private sealed record Member(string Type, string Name, ValidationGenerator.Place At);

    private sealed record Unread(EquatableArray<Member> Members);
}
