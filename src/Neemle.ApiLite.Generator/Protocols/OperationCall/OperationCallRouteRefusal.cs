using System;
using System.Collections.Generic;
using System.Linq;

namespace Neemle.ApiLite.Generator;

internal static class OperationCallRouteRefusal
{
    private const string DifferentBindings =
        "its routes bind its arguments differently and a request cannot say which route it means; give its routes "
        + "the same route and query parameters or remove the marker";

    internal static string? Of(
        IReadOnlyList<ApiGenerator.Action> routed, IReadOnlyList<ModelHookPlan?> plans)
    {
        if (routed.Select(x => x.Params).Distinct().Count() > 1) return DifferentBindings;
        var absences = routed.Select((action, index) => Absences(action, plans[index]));
        if (absences.Distinct().Count() > 1) return DifferentBindings;
        return routed.Select((action, index) => Unchecked(action, plans[index])).FirstOrDefault(x => x is not null);
    }

    private static EquatableArray<(string, bool, string?, bool, bool)> Absences(
        ApiGenerator.Action action, ModelHookPlan? plan) =>
    [
        .. OperationCallRoute.All(action.Route)
            .Where(x => ReadAs(x.Name, action, plan) is not null)
            .Select(x => (x.Name.ToUpperInvariant(), x.Required, x.Default, x.Constraints.Contains("decimal"),
                x.RuleOnEmpty(Parsed(x.Name, action)) is not null))
            .OrderBy(x => x.Item1, StringComparer.Ordinal),
    ];

    private static bool Parsed(string token, ApiGenerator.Action action) => action.Params.Any(x =>
        x.Kind == "route" && x.QueryRequired && string.Equals(x.Name, token, StringComparison.OrdinalIgnoreCase));

    private static string? Unchecked(ApiGenerator.Action action, ModelHookPlan? plan)
    {
        foreach (var token in OperationCallRoute.All(action.Route))
        {
            if (ReadAs(token.Name, action, plan) is not { } read) continue;
            var checkedAs = read is "dateonly" or "string" ? "required" : read;
            if (token.Constraints.FirstOrDefault(x => x != checkedAs && x != "required") is { } constraint)
                return "its route constrains '" + token.Name + "' with '" + constraint + "', which only REST's "
                    + "router checks; check the value in the action instead, or remove the marker";
        }

        return null;
    }

    private static string? ReadAs(string token, ApiGenerator.Action action, ModelHookPlan? plan)
    {
        var bound = action.Params
            .FirstOrDefault(x => x.Kind == "route" && string.Equals(x.Name, token, StringComparison.OrdinalIgnoreCase));
        if (bound is not null) return bound.QueryType ?? "string";
        return plan is not null && string.Equals(plan.Own.Token, token, StringComparison.OrdinalIgnoreCase)
            ? Kind(plan.Own.IdType)
            : null;
    }

    private static string Kind(string idType) => ModelHooks.Kind(idType) switch
    {
        IdKind.Int => "int",
        IdKind.Long => "long",
        IdKind.Text => "string",
        _ => "guid",
    };
}
