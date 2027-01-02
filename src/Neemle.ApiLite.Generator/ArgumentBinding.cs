using System;
using System.Collections.Generic;
using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

internal static class ArgumentBinding
{
    internal sealed record Bound(IEnumerable<CsStatement> Statements, CsExpression Argument)
    {
        internal bool ReadsValue { get; init; }

        internal CsStatement[] Early { get; init; } = [];
    }

    internal static Bound Placed(
        Bound bound, ApiGenerator.Action action, ApiGenerator.AParam p, ModelHookPlan? plan,
        EndpointDenialAudit? audit)
    {
        var asks = action.Authorize && (plan is not null || action.Permission is not null);
        if (!asks) return bound with { Statements = [.. bound.Early, .. bound.Statements], Early = [] };
        var keyed = p.Doc is not { HasConstraint: true }
            && string.Equals(audit?.EntityIdParameter, p.Name, StringComparison.OrdinalIgnoreCase);
        if (!bound.ReadsValue || keyed) return bound;
        return bound with { Statements = [], Early = [.. bound.Early, .. bound.Statements] };
    }

    internal static string? KeyDefault(ApiGenerator.Action action, ModelHookPlan? plan) =>
        action.Params.FirstOrDefault(p => p.Kind == "route" && Hooked(p, plan))?.Default;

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
                Taken(p, local)) { ReadsValue = true },
            _ => throw new ArgumentOutOfRangeException(nameof(p), p.Kind, "not a kind this builder binds"),
        };
    }

    private static Bound Routed(ApiGenerator.AParam p, ModelHookPlan? plan, ArgumentSource source)
    {
        var local = Cs.Id(p.Name);
        var checks = Judged(p, source);
        if (plan is not null && Hooked(p, plan)) return Held(p, plan, source, checks);
        var text = p.QueryType == "string" && p.Default is { } empty
            ? source with { RouteText = token => DeclaredDefault.OrWhenEmpty(source.RouteText(token), empty) }
            : source;
        var read = RouteBinding.Bind(new(p.Name, p.Name), p.QueryType, p.QueryRequired, text);
        return new(read.Concat(checks), p.QueryType == "string" ? local : Taken(p, local)) { ReadsValue = true };
    }

    private static bool Hooked(ApiGenerator.AParam p, ModelHookPlan? plan) =>
        plan is not null && p.ModelToken is not null && ModelHooks.Hooks(plan, p.ModelToken);

    private static Bound Held(
        ApiGenerator.AParam p, ModelHookPlan plan, ArgumentSource source, CsStatement[] checks)
    {
        var local = Cs.Id(p.Name);
        if (checks.Length == 0) return new([EndpointEmit.Route(p.Name, source.GateHeldId(plan))], local);
        var parsed = EndpointEmit.Route(p.Name, Cs.Id(EndpointEmit.IdLocal(plan.Own.Token)));
        return new([parsed, .. checks], local) { ReadsValue = true };
    }

    private static CsExpression Taken(ApiGenerator.AParam p, CsExpression sent)
    {
        if (p.Default is not { } declared) return sent;
        return p.TypeFull.EndsWith("?", StringComparison.Ordinal)
            ? DeclaredDefault.Kept(sent, declared)
            : DeclaredDefault.Or(sent, declared);
    }

    private static CsStatement[] Judged(ApiGenerator.AParam p, ArgumentSource source)
    {
        var checks = Checks(p, source).ToArray();
        if (p.Default is null || checks.Length == 0) return checks;
        var omitted = EndpointEmit.Global("System.String").Member("IsNullOrEmpty").Call(source.RouteText(p.Name));
        return [Cs.If(Cs.Unary(CsOperator.Not, omitted), Cs.Body(checks))];
    }

    private static IEnumerable<CsStatement> Checks(ApiGenerator.AParam p, ArgumentSource source) =>
        EndpointEmit.Checks(new(p.Name, p.Kind, p.QueryType, p.QueryRequired, p.Doc), source);
}
