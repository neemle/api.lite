using System;
using System.Collections.Generic;
using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

internal static class OperationCallSource
{
    internal const string Request = "__call__request";

    private const string Query = "__call__query";

    private const string TextValues = "Microsoft.Extensions.Primitives.StringValues";

    private static CsExpression Values => Cs.Id(Request).Member("Values");

    internal static ArgumentSource For(ApiGenerator.Action action) => EndpointEmit.Rest with
    {
        RouteText = token => Sent(action.Route, SentName(action, token)),
        Query = Cs.Id(Query),
        Refuse = text => [OperationCallAnswer.BadRequest(text)],
    };

    internal static string SentName(ApiGenerator.Action action, string token) =>
        action.Params
            .FirstOrDefault(x => x.Kind == "route" && string.Equals(x.Name, token, StringComparison.OrdinalIgnoreCase))
            ?.Name ?? token;

    internal static IEnumerable<CsStatement> Lookup(ApiGenerator.Action action)
    {
        if (!action.Params.Any(x => x.Kind == "query")) yield break;
        var names = EndpointEmit.Global("System.StringComparer").Member("OrdinalIgnoreCase");
        var key = Of(Cs.Id("__s").Member("Key"));
        var grouped = Linq.Member("GroupBy").Call(Values, key, Of(Cs.Id("__s").Member("Value")), names);
        var concat = EndpointEmit.Global(TextValues).Member("Concat");
        var joined = Of(Linq.Member("Aggregate").Call(Cs.Id("__s"), concat));
        var merged = Linq.Member("ToDictionary").Call(grouped, key, joined, names);
        var type = EndpointEmit.GlobalType("Microsoft.AspNetCore.Http.QueryCollection");
        yield return Cs.Var(Query, McpToolEmit.New(type, merged));
    }

    private static CsExpression Linq => EndpointEmit.Global("System.Linq.Enumerable");

    private static CsExpression Of(CsExpression body) =>
        Cs.Lambda(body, Cs.LambdaParameter("__s")) with { IsStatic = true };

    private static CsExpression Sent(string route, string name)
    {
        var read = EndpointEmit.Global("System.Collections.Generic.CollectionExtensions")
            .Member("GetValueOrDefault");
        var sent = OperationCallRoute.Of(route, name).Default is { } fallback
            ? read.Call(
                Values, Cs.Literal(name),
                McpToolEmit.New(EndpointEmit.GlobalType(TextValues), Cs.Literal(fallback)))
            : read.Call(Values, Cs.Literal(name));
        return sent.Member("ToString").Call();
    }
}
