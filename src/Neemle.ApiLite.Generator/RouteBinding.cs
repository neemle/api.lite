using System.Collections.Generic;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

internal static class RouteBinding
{
    internal static IEnumerable<CsStatement> Bind(string name, string? queryType, bool required) =>
        Bind(name, name, queryType, required);

    internal static IEnumerable<CsStatement> Bind(string local, string token, string? queryType, bool required)
    {
        var raw = EndpointEmit.RouteValue(token);
        if (queryType is null or "string")
        {
            yield return Cs.Var(local, raw);
            yield break;
        }

        if (!required)
        {
            yield return Cs.Var(local, EndpointEmit.Parsed(queryType, "__rt_" + token, raw));
            yield break;
        }

        var held = "__rv_" + token;
        yield return Cs.Var(held, EndpointEmit.Parsed(queryType, "__rt_" + token, raw));
        yield return EndpointEmit.Refuse(
            CsEmit.IsNull(Cs.Id(held)), EndpointEmit.Text(EndpointEmit.Error(Refusal(token, queryType)), 400));
        yield return Cs.Var(local, Cs.Id(held).Member("Value"));
    }

    internal static IEnumerable<CsStatement> Id(string local, string token, string idType) =>
        Bind(local, token, Kind(idType), true);

    internal static string Refusal(string token, string queryType) =>
        $"route parameter '{token}' must be a valid {queryType}";

    private static string? Kind(string idType) => ModelHooks.Kind(idType) switch
    {
        IdKind.Text => null,
        IdKind.Int => "int",
        IdKind.Long => "long",
        _ => "guid",
    };
}
