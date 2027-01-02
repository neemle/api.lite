using System;
using System.Collections.Generic;
using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

internal static class ArgumentBinding
{
    internal sealed record Bound(IEnumerable<CsStatement> Statements, CsExpression Argument);

    internal static Bound Of(ApiGenerator.AParam p, ModelHookPlan? plan, ArgumentSource source)
    {
        var local = Cs.Id(p.Name);
        return p.Kind switch
        {
            "current" => new([], p.TypeFull == "System.Guid" ? CurrentUserEmit.Id : source.Caller.User),
            "pat" => new([Cs.Local(EndpointEmit.GlobalType(p.TypeFull), p.Name, source.Caller.Pat)], local),
            "route" => Routed(p, plan, source),
            "query" => new(
                EndpointEmit.Query(p.Name, p.QueryType!, p.QueryRequired, source).Concat(Checks(p, source)),
                Taken(p, local)),
            _ => throw new ArgumentOutOfRangeException(nameof(p), p.Kind, "not a kind this builder binds"),
        };
    }

    private static Bound Routed(ApiGenerator.AParam p, ModelHookPlan? plan, ArgumentSource source)
    {
        var local = Cs.Id(p.Name);
        if (plan is not null && p.ModelToken is not null && ModelHooks.Hooks(plan, p.ModelToken))
            return new([EndpointEmit.Route(p.Name, source.GateHeldId(plan)), .. Checks(p, source)], local);
        var text = p is { QueryType: "string", Default: { } empty }
            ? source with { RouteText = token => DeclaredDefault.OrWhenEmpty(source.RouteText(token), empty) }
            : source;
        var read = RouteBinding.Bind(new(p.Name, p.Name), p.QueryType, p.QueryRequired, text);
        return new(read.Concat(Checks(p, source)), p.QueryType == "string" ? local : Taken(p, local));
    }

    private static CsExpression Taken(ApiGenerator.AParam p, CsExpression sent) =>
        p.Default is { } declared ? DeclaredDefault.Or(sent, declared) : sent;

    private static IEnumerable<CsStatement> Checks(ApiGenerator.AParam p, ArgumentSource source) =>
        EndpointEmit.Checks(new(p.Name, p.Kind, p.QueryType, p.QueryRequired, p.Doc), source);
}
