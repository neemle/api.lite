using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Neemle.ApiLite.Generator;

internal static class InertToolParameters
{
    internal const string ReferencedStep = "ApiLiteApiReferencedToolRead";

    internal static void Register(
        IncrementalGeneratorInitializationContext context, IncrementalValueProvider<bool> standDown)
    {
        RegisterReferenced(context, standDown);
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

    internal static bool IsInert(IParameterSymbol parameter) =>
        ApiGenerator.HasInertParameterValidation(parameter) || HasIgnoredTarget(parameter);

    private static bool HasIgnoredTarget(IParameterSymbol parameter) =>
        Written(parameter).Any(written => ConstructorParameterRules
            .IgnoredTargets(((ISourceAssemblySymbol)parameter.ContainingAssembly).Compilation, written)
            .Any(found => ValidationKinds.IsValidationAttribute(found.Class)));

    private static IEnumerable<ParameterSyntax> Written(IParameterSymbol parameter)
    {
        var method = (IMethodSymbol)parameter.ContainingSymbol;
        return new[] { method, method.PartialDefinitionPart, method.PartialImplementationPart }
            .OfType<IMethodSymbol>()
            .SelectMany(part => part.Parameters[parameter.Ordinal].DeclaringSyntaxReferences)
            .Select(reference => reference.GetSyntax())
            .OfType<ParameterSyntax>();
    }

    private static Tool Read(IMethodSymbol method)
    {
        var route = Route(method);
        IEnumerable<Inert> inert = ReadByRest(method.PartialDefinitionPart ?? method)
            ? []
            : method.Parameters.Where(IsInert)
                .Select(p => new Inert(p.Locations[0], p.Name, method.Name, route));
        return new Tool(inert.ToImmutableArray());
    }

    private static string Route(IMethodSymbol method) =>
        "tools/call " + ApiGenerator.AttrArg(method, McpToolGenerator.ToolAttribute);

    private static void RegisterReferenced(
        IncrementalGeneratorInitializationContext context, IncrementalValueProvider<bool> standDown)
    {
        var hosted = context.SyntaxProvider
            .ForAttributeWithMetadataName(McpToolGenerator.HostAttribute,
                static (n, _) => n is ClassDeclarationSyntax,
                static (_, _) => true)
            .Collect()
            .Select(static (hosts, _) => !hosts.IsEmpty);
        var found = hosted.Combine(context.CompilationProvider)
            .ReadUnlessStoodDown(standDown, static (pair, _) =>
                pair.Left ? ReadReferenced(pair.Right) : EquatableArray<Referenced>.Empty,
                EquatableArray<Referenced>.Empty)
            .WithTrackingName(ReferencedStep);

        context.RegisterApiLiteOutput(found, static (spc, parameters) =>
        {
            foreach (var p in parameters)
                spc.ReportDiagnostic(ReferenceRemedy.Create(
                    ApiGenerator.InertParameterValidation, Location.None, true, p.Parameter, p.Method, p.Route));
        });
    }

    private static EquatableArray<Referenced> ReadReferenced(Compilation compilation) =>
        McpToolGenerator.Actions(compilation)
            .Where(method => !SymbolEqualityComparer.Default.Equals(method.ContainingAssembly, compilation.Assembly))
            .SelectMany(ParametersOf)
            .ToImmutableArray();

    private static IEnumerable<Referenced> ParametersOf(IMethodSymbol method)
    {
        var name = ReferenceRemedy.Of(
            method.ContainingType.ToDisplayString() + "." + method.Name, method.ContainingAssembly);
        var route = Route(method);
        return method.Parameters.Where(ApiGenerator.HasInertParameterValidation)
            .Select(p => new Referenced(p.Name, name, route));
    }

    private static bool ReadByRest(IMethodSymbol method) =>
        method.ContainingType is { TypeKind: TypeKind.Class, IsRecord: false } type
        && ApiGenerator.HasAttr(type, "Neemle.ApiLite.ApiControllerAttribute")
        && ApiGenerator.PublicConstructor(type) is not null
        && ApiGenerator.VerbActions(type)
            .Any(action => SymbolEqualityComparer.Default.Equals(action.Method, method));

    private sealed record Tool(EquatableArray<Inert> Parameters);

    private sealed record Inert(Location Where, string Parameter, string Method, string Route);

    private sealed record Referenced(string Parameter, string Method, string Route);
}
