using System.Collections.Generic;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

internal static class RouteBinding
{
    internal sealed record Names(string Local, string Token, string? Held = null);

    internal static IEnumerable<CsStatement> Bind(string name, string? queryType, bool required) =>
        Bind(new Names(name, name), queryType, required, EndpointEmit.Rest);

    internal static IEnumerable<CsStatement> Bind(
        Names names, string? queryType, bool required, ArgumentSource source)
    {
        var (local, token, held) = names;
        var raw = source.RouteText(token);
        var parsed = "__rt_" + (held ?? token);
        if (queryType is null or "string")
        {
            yield return Cs.Var(local, raw);
            yield break;
        }

        yield return EndpointEmit.AsSent(raw, Refusal(token, queryType), source);
        if (!required)
        {
            yield return Cs.Var(local, EndpointEmit.Parsed(queryType, parsed, raw));
            yield return EndpointEmit.Unparsed(local, raw, Refusal(token, queryType), source);
            yield break;
        }

        held ??= "__rv_" + token;
        yield return Cs.Var(held, EndpointEmit.Parsed(queryType, parsed, raw));
        yield return EndpointEmit.Refuse(CsEmit.IsNull(Cs.Id(held)), Refusal(token, queryType), source);
        yield return Cs.Var(local, Cs.Id(held).Member("Value"));
    }

    internal static IEnumerable<CsStatement> Audit(string token, ArgumentSource source) =>
        Bind(new(EndpointEmit.AuditLocal(token), token, "__ev_" + token), "guid", true, source);

    internal static IEnumerable<CsStatement> Id(string local, string token, string idType, ArgumentSource source) =>
        Bind(new(local, token), Kind(idType), true, source);

    internal static IEnumerable<CsStatement> Id(
        string local, ModelDeclaration own, string declared, ArgumentSource source)
    {
        var raw = source.RouteText(own.Token);
        if (Kind(own.IdType) is not { } kind)
        {
            yield return Cs.Var(local, DeclaredDefault.OrWhenEmpty(raw, declared));
            yield break;
        }

        var sent = "__sent_" + own.Token;
        foreach (var statement in Bind(new(sent, own.Token), kind, false, source)) yield return statement;
        yield return Cs.Var(local, DeclaredDefault.Or(Cs.Id(sent), declared));
    }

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
