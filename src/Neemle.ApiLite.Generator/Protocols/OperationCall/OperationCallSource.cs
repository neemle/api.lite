using System;
using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

internal static class OperationCallSource
{
    private static CsExpression Values => Cs.Id("__request").Member("Values");

    internal static ArgumentSource For(ApiGenerator.Action action) => EndpointEmit.Rest with
    {
        RouteText = token => Sent(SentName(action, token)),
        Query = Values,
        Refuse = text => [OperationCallAnswer.BadRequest(text)],
    };

    internal static string SentName(ApiGenerator.Action action, string token) =>
        action.Params
            .FirstOrDefault(x => x.Kind == "route" && string.Equals(x.Name, token, StringComparison.OrdinalIgnoreCase))
            ?.Name ?? token;

    private static CsExpression Sent(string name) =>
        EndpointEmit.Global("System.Collections.Generic.CollectionExtensions").Member("GetValueOrDefault")
            .Call(Values, Cs.Literal(name)).Member("ToString").Call();
}
