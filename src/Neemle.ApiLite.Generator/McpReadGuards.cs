using System;
using System.Collections.Generic;
using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Gen = Neemle.ApiLite.Generator.McpToolEmit;

namespace Neemle.ApiLite.Generator;

internal static class McpReadGuards
{
    internal static IEnumerable<CsStatement> Arguments(
        CsExpression args, IReadOnlyList<string> names, string helper, string local,
        Func<CsExpression, CsExpression> answer)
    {
        if (ParsedForm(helper) is not { } form) return Enumerable.Empty<CsStatement>();
        return names.Select((name, at) =>
        {
            var error = $"__g{local.TrimStart('_')}_{at}";
            return Cs.If(
                Unread(args, Cs.Id("__a"), name, form, Gen.OutVar(error)),
                Cs.Body(Cs.Return(answer(Cs.Id(error)))));
        });
    }

    internal static IEnumerable<CsStatement> Member(CsExpression args, string name, string helper)
    {
        if (MemberForm(helper) is not { } form) yield break;
        var path = Cs.Binary(CsOperator.Add, Cs.Id("__path"), Cs.Literal("."));
        yield return Cs.If(
            Unread(args, Cs.Id("__el"), name, form, Gen.Out(Cs.Id("__err"))),
            Cs.Body(
                Gen.Assign("__err", Cs.Binary(CsOperator.Add, path, Cs.Id("__err"))),
                Cs.Return(Cs.Literal(false))));
    }

    private static CsExpression Unread(
        CsExpression args, CsExpression source, string name, string form, CsExpression error) =>
        Gen.Not(args.Member("TryReadable").Call(source, Cs.Literal(name), Cs.Literal(form), error));

    private static string? ParsedForm(string helper) => helper switch
    {
        "GidN" => "uuid",
        "IntN" => "integer",
        "DblN" => "number",
        "ValueN" => "json",
        _ => null,
    };

    private static string? MemberForm(string helper) => helper switch
    {
        "BoolN" => "boolean",
        "Str" => "string",
        _ => ParsedForm(helper),
    };
}
