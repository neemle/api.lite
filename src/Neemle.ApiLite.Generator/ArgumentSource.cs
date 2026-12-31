using System;
using System.Collections.Generic;
using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

// Where the statements that read a caller's arguments take their values from, and where a refusal goes. REST's own is
// EndpointEmit.Rest.
//   Route   the sent text of a route token, "" when none was sent
//   Gated   the id a model gate holds for the route token it hooks, which is read from no sent text here
//   Query   the query values: indexed by name, an absent name giving no text, and asked through TryGetValue, as
//           IQueryCollection answers, which also matches a name without case
//   User    the caller's identifier, as text
//   Pat     what a [CurrentPat] parameter is handed
//   Refuse  the statements that answer a refusal's text and leave the method
internal sealed record ArgumentSource(
    Func<string, CsExpression> Route, Func<ModelHookPlan, CsExpression> Gated, CsExpression Query,
    CsExpression User, CsExpression Pat, ArgumentSource.Refusal Refuse)
{
    internal delegate CsStatement[] Refusal(string text);
}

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
            "current" => new([], p.TypeFull == "System.Guid" ? CurrentUserEmit.Id : source.User),
            "pat" => new([Cs.Local(EndpointEmit.GlobalType(p.TypeFull), p.Name, source.Pat)], local),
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
            : RouteBinding.Bind(p.Name, p.Name, p.QueryType, p.QueryRequired, source);

    private static IEnumerable<CsStatement> Checks(ApiGenerator.AParam p, ArgumentSource source) =>
        EndpointEmit.Checks(p.Name, p.Kind, p.QueryType, p.QueryRequired, p.Doc, source);
}
