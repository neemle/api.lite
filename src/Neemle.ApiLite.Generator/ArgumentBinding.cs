using System;
using System.Collections.Generic;
using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

// The one builder of what a route, query, [CurrentUser] or [CurrentPat] parameter is bound by, over a source. The
// refusal of a caller whose identifier is no GUID is not a parameter's own: CurrentUserEmit.Refusal writes it, once,
// over the same source.
internal static class ArgumentBinding
{
    internal sealed record Bound(IEnumerable<CsStatement> Statements, CsExpression Argument);

    // p is a route, query, [CurrentUser] or [CurrentPat] parameter; plan is the action's model gates, or none.
    internal static Bound Of(ApiGenerator.AParam p, ModelHookPlan? plan, ArgumentSource source)
    {
        var local = Cs.Id(p.Name);
        return p.Kind switch
        {
            "current" => new([], p.TypeFull == "System.Guid" ? CurrentUserEmit.Id : source.Caller.User),
            "pat" => new([Cs.Local(EndpointEmit.GlobalType(p.TypeFull), p.Name, source.Caller.Pat)], local),
            "route" => new(Route(p, plan, source).Concat(Checks(p, source)), local),
            "query" => new(
                EndpointEmit.Query(p.Name, p.QueryType!, p.QueryRequired, source).Concat(Checks(p, source)), local),
            _ => throw new ArgumentOutOfRangeException(nameof(p), p.Kind, "not a kind this builder binds"),
        };
    }

    // A route token a model gate hooks is what the gate already holds; every other one is read from the source.
    private static IEnumerable<CsStatement> Route(ApiGenerator.AParam p, ModelHookPlan? plan, ArgumentSource source) =>
        plan is not null && p.ModelToken is not null && ModelHooks.Hooks(plan, p.ModelToken)
            ? [EndpointEmit.Route(p.Name, source.Gated(plan))]
            : RouteBinding.Bind(new(p.Name, p.Name), p.QueryType, p.QueryRequired, source);

    private static IEnumerable<CsStatement> Checks(ApiGenerator.AParam p, ArgumentSource source) =>
        EndpointEmit.Checks(new(p.Name, p.Kind, p.QueryType, p.QueryRequired, p.Doc), source);
}
