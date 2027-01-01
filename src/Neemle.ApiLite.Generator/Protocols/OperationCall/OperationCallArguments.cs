using System.Collections.Generic;
using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

internal static class OperationCallArguments
{
    internal const string Token = "__ct";

    internal static bool Carried(string kind) => kind is "abort" or "current" or "pat" or "route" or "query";

    internal static List<ArgumentBinding.Bound> Bind(
        ApiGenerator.Action action, ModelHookPlan? plan, ArgumentSource source) =>
        action.Params.Select(p => p.Kind == "abort"
            ? new ArgumentBinding.Bound([], Cs.Id(Token))
            : Present(action, p, source, ArgumentBinding.Of(p, plan, source))).ToList();

    private static ArgumentBinding.Bound Present(
        ApiGenerator.Action action, ApiGenerator.AParam parameter, ArgumentSource source,
        ArgumentBinding.Bound bound) =>
        Unrefused(action, parameter)
            ? bound with { Statements = bound.Statements.Prepend(OperationCallGates.Required(parameter.Name, source)) }
            : bound;

    private static bool Unrefused(ApiGenerator.Action action, ApiGenerator.AParam parameter) =>
        parameter.Kind == "route"
        && (parameter.QueryType is null or "string" || !parameter.QueryRequired)
        && OperationCallRoute.Of(action.Route, parameter.Name) is { Required: true };
}
