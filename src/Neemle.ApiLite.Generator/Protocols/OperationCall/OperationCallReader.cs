using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class OperationCallReader
{
    internal static OperationCallModel? Read(
        IMethodSymbol marked, ApiLiteBindings bindings, ModelDeclarations declarations)
    {
        var method = marked.PartialDefinitionPart ?? marked;
        if (ApiGenerator.PublicConstructor(method.ContainingType) is not { } constructor) return null;
        var operations = Operations(method, declarations);
        return operations.Count > 0 && operations.All(x => Carries(x, bindings))
            ? Model(method, constructor, operations[0])
            : null;
    }

    private static List<Operation> Operations(IMethodSymbol method, ModelDeclarations declarations) =>
        OperationReader.VerbsOf(method, ApiGenerator.ReadRoutePrefix(method.ContainingType))
            .Select(x => OperationReader.Read(x.Method, x.Verb, x.RawRoute, x.Route, declarations))
            .ToList();

    private static bool Carries(Operation operation, ApiLiteBindings bindings) =>
        operation.Returns.Carrier == bindings.Outcome
        && operation.Parameters.All(p => p.Role == ParameterRole.Token)
        && !Asks(operation.Security);

    private static bool Asks(ActionSecurity.Security security)
    {
        var hooked = ModelHooks.HookTokens(security.SkipResourceGates, security.ModelTokens);
        return security.Permission is not null
            || security.Gates.Count > 0
            || ModelHooks.Runs(security.Authorize, hooked);
    }

    private static OperationCallModel Model(IMethodSymbol method, IMethodSymbol constructor, Operation operation)
    {
        var target = new OperationCallModel.Target(
            method.ContainingType.ToDisplayString(),
            [.. constructor.Parameters.Select(p => p.Type.ToDisplayString())],
            method.Name, operation.Parameters.Count);
        var mask = operation.Refusals is { } declared && declared.Mask.Length > 0 ? declared : null;
        return new OperationCallModel(
            ClassName(method), target, operation.Security.Authorize, operation.Returns.OkType!, mask);
    }

    private static string ClassName(IMethodSymbol method)
    {
        var signature = method.ContainingAssembly.Name + "|" + method.GetDocumentationCommentId();
        return $"{method.ContainingType.Name}_{method.Name}_{StableHash(signature):x16}Call";
    }

    private static ulong StableHash(string text) =>
        Encoding.UTF8.GetBytes(text)
            .Aggregate(14695981039346656037UL, (hash, b) => unchecked((hash ^ b) * 1099511628211UL));
}
