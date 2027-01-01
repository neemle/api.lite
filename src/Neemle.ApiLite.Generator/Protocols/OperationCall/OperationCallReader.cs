using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

// The operation call of a marked action REST maps, or nothing where no call is written for it. A call is written only
// for an action whose REST endpoint does nothing the call does not do yet, so that no declared check and no sent value
// is ever passed over: the part that adds a step (APIL-238 the checks, APIL-240 the route and query arguments, APIL-239
// the body) also widens Carries. The one REST step no part has added yet and no declaration names is the admission
// stage, which is APIL-238's.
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

    // One for each verb of the method. No other method of the controller is read.
    private static List<Operation> Operations(IMethodSymbol method, ModelDeclarations declarations) =>
        OperationReader.VerbActions(method.ContainingType)
            .Where(x => SymbolEqualityComparer.Default.Equals(x.Method, method))
            .Select(x => OperationReader.Read(x.Method, x.Verb, x.RawRoute, x.Route, declarations))
            .ToList();

    // The action answers with the bound Outcome, takes nothing a caller sends or authentication supplies, and declares
    // no check beyond being authenticated.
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
        var mask = operation.Refusals is { Mask.Length: > 0 } declared ? declared : null;
        return new OperationCallModel(
            ClassName(method), target, operation.Security.Authorize, operation.Returns.OkType!, mask);
    }

    // A name of the method alone, whatever else is marked: the controller and the action for a reader, then a hash of
    // the assembly and of the method's whole signature, which keeps overloads and like named controllers apart.
    private static string ClassName(IMethodSymbol method) =>
        method.ContainingType.Name + "_" + method.Name + "_"
        + Hash(method.ContainingAssembly.Name + "|" + method.GetDocumentationCommentId()).ToString("x16") + "Call";

    // FNV-1a: the same on every run, which string.GetHashCode is not.
    private static ulong Hash(string text) =>
        Encoding.UTF8.GetBytes(text)
            .Aggregate(14695981039346656037UL, (hash, b) => unchecked((hash ^ b) * 1099511628211UL));
}
