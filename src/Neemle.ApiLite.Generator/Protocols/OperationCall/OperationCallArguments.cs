using System.Collections.Generic;
using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

internal static class OperationCallArguments
{
    internal const string Token = "__call__ct";

    internal static bool Carried(string kind) => kind is "abort" or "current" or "pat" or "route" or "query";

    internal static List<ArgumentBinding.Bound> Bind(
        ApiGenerator.Action action, ModelHookPlan? plan, ArgumentSource source)
    {
        var audit = DenialAuditEntity.Filed(action, plan);
        ArgumentBinding.Bound One(ApiGenerator.AParam p) => ArgumentBinding.Placed(
            Present(action, p, source, ArgumentBinding.Of(p, plan, source)), action, p, plan, audit);
        return action.Params.Select(p => p.Kind == "abort"
            ? new ArgumentBinding.Bound([], Cs.Id(Token))
            : One(p)).ToList();
    }

    private static ArgumentBinding.Bound Present(
        ApiGenerator.Action action, ApiGenerator.AParam parameter, ArgumentSource source,
        ArgumentBinding.Bound bound) =>
        parameter.Kind == "route"
            ? bound with { Statements = [.. Routed(action, parameter, source), .. bound.Statements] }
            : bound;

    private static IEnumerable<CsStatement> Routed(
        ApiGenerator.Action action, ApiGenerator.AParam parameter, ArgumentSource source)
    {
        var token = OperationCallRoute.Of(action.Route, parameter.Name);
        var unrefused = parameter.QueryType is null or "string" || !parameter.QueryRequired;
        if (token.Required && unrefused) yield return OperationCallGates.Required(parameter.Name, source);
        if (token.Constraints.Contains("decimal")) yield return Decimal(parameter.Name, source);
        if (token.RuleOnEmpty(parameter.QueryRequired) is { } rule)
            yield return SentEmpty(parameter.Name, rule, source);
    }

    private static CsStatement SentEmpty(string name, string rule, ArgumentSource source)
    {
        var sent = Cs.Id(OperationCallSource.Request).Member("Values").Member("ContainsKey")
            .Call(Cs.Literal(name));
        var empty = EndpointEmit.Global("System.String").Member("IsNullOrEmpty").Call(source.RouteText(name));
        var refused = Cs.Binary(CsOperator.AndAlso, sent, empty);
        var text = rule == "required" ? $"route parameter '{name}' is required" : RouteBinding.Refusal(name, rule);
        return EndpointEmit.Refuse(refused, text, source);
    }

    private static CsStatement Decimal(string name, ArgumentSource source)
    {
        var raw = source.RouteText(name);
        var number = EndpointEmit.Global("System.Globalization.NumberStyles").Member("Number");
        var culture = EndpointEmit.Global("System.Globalization.CultureInfo").Member("InvariantCulture");
        var read = EndpointEmit.Attempt("System.Decimal", "__call__decimal_" + name, raw, number, culture);
        var sent = Cs.Unary(CsOperator.Not, EndpointEmit.Global("System.String").Member("IsNullOrEmpty").Call(raw));
        var refused = Cs.Binary(CsOperator.AndAlso, sent, Cs.Unary(CsOperator.Not, read));
        return EndpointEmit.Refuse(refused, RouteBinding.Refusal(name, "decimal"), source);
    }
}
