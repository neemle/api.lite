using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class OperationReader
{
    internal static IEnumerable<(IMethodSymbol Method, Operation Operation)> Read(
        INamedTypeSymbol controller, ModelDeclarations declarations) =>
        VerbActions(controller).Select(action => (action.Method, Read(
            action.Method, action.Verb, action.RawRoute, action.Route, declarations)));

    internal static IEnumerable<(IMethodSymbol Method, Operation Operation)> Read(
        IMethodSymbol method, ModelDeclarations declarations) =>
        VerbsOf(method, ApiGenerator.ReadRoutePrefix(method.ContainingType)).Select(action => (action.Method, Read(
            action.Method, action.Verb, action.RawRoute, action.Route, declarations)));

    internal static IEnumerable<(IMethodSymbol Method, string Verb, string RawRoute, string Route,
        ImmutableHashSet<string> Tokens)> VerbActions(INamedTypeSymbol controller)
    {
        var prefix = ApiGenerator.ReadRoutePrefix(controller);
        return controller.GetMembers().OfType<IMethodSymbol>().SelectMany(method => VerbsOf(method, prefix));
    }

    internal static IEnumerable<(IMethodSymbol Method, string Verb, string RawRoute, string Route,
        ImmutableHashSet<string> Tokens)> VerbsOf(
        IMethodSymbol method, (bool OptIn, string GlobalPrefix, string CtrlPrefix) prefix)
    {
        foreach (var attribute in method.GetAttributes())
        {
            var verb = VerbOf(attribute);
            if (verb is null || attribute.ConstructorArguments.Length == 0) continue;
            var rawRoute = attribute.ConstructorArguments[0].Value as string ?? "/";
            var route = prefix.OptIn
                ? ApiGenerator.CombineRoute(prefix.GlobalPrefix, prefix.CtrlPrefix, rawRoute)
                : rawRoute;
            yield return (method, verb, rawRoute, route, Tokens(route));
        }
    }

    internal static string? VerbOf(AttributeData attribute) => attribute.ClassName() switch
    {
        "Neemle.ApiLite.GetAttribute" => "Get",
        "Neemle.ApiLite.PostAttribute" => "Post",
        "Neemle.ApiLite.PutAttribute" => "Put",
        "Neemle.ApiLite.DeleteAttribute" => "Delete",
        _ => null,
    };

    internal static Operation.RefusalMask RefusalsOf(AttributeData tool) => new(
        Argument(tool, "Mask").Value as string ?? "",
        (Argument(tool, "EntryMask").Value as string ?? "").Trim(),
        [.. Listed(Argument(tool, "PublishedRefusals")).Select(x => x.Value as string ?? "")]);

    internal static Operation Read(
        IMethodSymbol method, string verb, string rawRoute, string route, ModelDeclarations declarations)
    {
        var tokens = Tokens(route);
        return new Operation(
            method.Name, verb, rawRoute, route, [.. RouteTokenReader.Names(route)],
            [.. method.Parameters.Select(p => Parameter(p, tokens))], Result(method.ReturnType),
            ActionSecurity.Of(method, declarations, tokens), Refusals(method));
    }

    private static ImmutableHashSet<string> Tokens(string route) =>
        RouteTokenReader.Names(route).ToImmutableHashSet(System.StringComparer.OrdinalIgnoreCase);

    private static Operation.Parameter Parameter(IParameterSymbol parameter, ImmutableHashSet<string> tokens)
    {
        var role = ParameterRoles.Of(parameter, tokens);
        var declared = role is ParameterRole.Route or ParameterRole.Query ? DeclaredDefault.Of(parameter) : null;
        return new Operation.Parameter(
            parameter.Name, parameter.Type.ToDisplayString(), role, ParameterRoles.QueryTypeOf(parameter.Type),
            declared is not null || ParameterRoles.IsOptionalQuery(parameter.Type), ApiParams.Read(parameter),
            declared);
    }

    private static Operation.Result Result(ITypeSymbol type) => new(
        type.ToDisplayString(), ApiGenerator.OutcomeCarrier(type), ApiGenerator.OutcomeOkTypeName(type),
        ApiGenerator.OutcomeShape(type)?.TypeArguments[0].ToDisplayString(), ApiGenerator.OutcomeCarriesOkStatus(type));

    private static Operation.RefusalMask? Refusals(IMethodSymbol method)
    {
        var tool = method.GetAttributes().FirstOrDefault(a => a.ClassName() == McpToolGenerator.ToolAttribute);
        return tool is null ? null : RefusalsOf(tool);
    }

    private static TypedConstant Argument(AttributeData attribute, string key) =>
        attribute.NamedArguments.FirstOrDefault(n => n.Key == key).Value;

    private static ImmutableArray<TypedConstant> Listed(TypedConstant argument) =>
        argument is { Kind: TypedConstantKind.Array, IsNull: false }
            ? argument.Values
            : ImmutableArray<TypedConstant>.Empty;
}
