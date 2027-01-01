using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class OperationCallReader
{
    private const string DifferentModels =
        "its routes ask about different models and a request cannot say which route it means; give its routes one "
        + "model token or remove the marker";

    internal static Reading Read(IMethodSymbol marked, Compilation compilation, Settings settings)
    {
        var method = marked.PartialDefinitionPart ?? marked;
        if (ApiGenerator.PublicConstructor(method.ContainingType) is not { } constructor) return new(null, null);
        var routed = Routes(method, settings.Declarations);
        if (routed.Count == 0) return new(null, null);
        if (Refusal(routed, compilation, settings) is { } reason) return new(null, reason);
        return routed.All(x => Carries(x.Action, settings.Bindings))
            ? new(Model(method, constructor, routed[0]), null)
            : new(null, null);
    }

    private static List<Routed> Routes(IMethodSymbol method, ModelDeclarations declarations)
    {
        var reads = OperationReader.VerbsOf(method, ApiGenerator.ReadRoutePrefix(method.ContainingType))
            .Select(x => (x.Method, Operation: OperationReader.Read(
                x.Method, x.Verb, x.RawRoute, x.Route, declarations)))
            .ToList();
        var rest = ApiGenerator.ReadController(method.ContainingType, declarations, reads: reads).Actions;
        return reads.Select((read, index) => new Routed(read.Method, read.Operation, rest[index])).ToList();
    }

    private static string? Refusal(IReadOnlyList<Routed> routed, Compilation compilation, Settings settings)
    {
        var plans = routed.Select(x => ModelHooks.Plan(x.Action, settings.Declarations)).ToList();
        if (plans.Select(x => x?.Own.Token).Distinct().Count() > 1) return DifferentModels;
        if (OperationCallRouteRefusal.Of([.. routed.Select(x => x.Action)], plans) is { } reason) return reason;
        return plans[0] is { } plan ? Unsendable(plan, routed[0], compilation, settings) : null;
    }

    private static string? Unsendable(
        ModelHookPlan plan, Routed routed, Compilation compilation, Settings settings)
    {
        if (!routed.Action.Params.Any(x => x.Kind == "body")) return null;
        var wire = WireShape.Of(routed.Method, routed.Operation, compilation, settings.Wire, settings.Bindings);
        var name = OperationCallSource.SentName(routed.Action, plan.Own.Token);
        var fields = RequestShape.Of(routed.Operation, wire, settings.Declarations).Fields;
        return fields.Count(x => x.Name == name) > 1
            ? "its request cannot carry the model id '" + name + "' its gate asks about, since another field has "
                + "that name; rename that field or remove the marker"
            : null;
    }

    private static bool Carries(ApiGenerator.Action action, ApiLiteBindings bindings) =>
        action.OutcomeCarrier == bindings.Outcome
        && action.Params.All(x => OperationCallArguments.Carried(x.Kind));

    private static OperationCallModel Model(IMethodSymbol method, IMethodSymbol constructor, Routed routed)
    {
        var target = new OperationCallModel.Target(
            method.ContainingType.ToDisplayString(),
            [.. constructor.Parameters.Select(p => p.Type.ToDisplayString())]);
        var mask = routed.Operation.Refusals is { } declared && declared.Mask.Length > 0 ? declared : null;
        return new OperationCallModel(
            ClassName(method), target, routed.Action, routed.Operation.Returns.OkType!, mask);
    }

    private static string ClassName(IMethodSymbol method)
    {
        var signature = method.ContainingAssembly.Name + "|" + method.GetDocumentationCommentId();
        return $"{method.ContainingType.Name}_{method.Name}_{StableHash(signature):x16}Call";
    }

    private static ulong StableHash(string text) =>
        Encoding.UTF8.GetBytes(text)
            .Aggregate(14695981039346656037UL, (hash, b) => unchecked((hash ^ b) * 1099511628211UL));

    internal sealed record Settings(
        ApiLiteBindings Bindings, ModelDeclarations Declarations, OpenApiWireSettings Wire);

    internal sealed record Reading(OperationCallModel? Call, string? Refusal);

    private sealed record Routed(IMethodSymbol Method, Operation Operation, ApiGenerator.Action Action);
}
