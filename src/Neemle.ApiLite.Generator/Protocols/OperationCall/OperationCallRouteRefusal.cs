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
        if (routed.Select(Absences).Distinct().Count() > 1) return DifferentBindings;
        return routed.Select((action, index) => Unchecked(action, plans[index])).FirstOrDefault(x => x is not null);
    }

    private static EquatableArray<(bool, string?)> Absences(ApiGenerator.Action action) =>
    [
        .. action.Params
            .Where(x => x.Kind == "route")
            .Select(x => OperationCallRoute.Of(action.Route, x.Name))
            .Select(x => (x?.Required ?? false, x?.Default)),
    ];

    private static string? Unchecked(ApiGenerator.Action action, ModelHookPlan? plan)
    {
        foreach (var token in OperationCallRoute.All(action.Route))
        {
            if (ReadAs(token.Name, action, plan) is not { } read) continue;
            if (token.Constraints.FirstOrDefault(x => x != read && x != "required") is { } constraint)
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
