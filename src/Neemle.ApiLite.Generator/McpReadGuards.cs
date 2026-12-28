using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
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

    internal static bool AsksSent(IPropertySymbol member, bool systemTextJson) =>
        member.Type.NullableAnnotation != NullableAnnotation.NotAnnotated
        && RequiredMembers.IsMarked(member, systemTextJson);

    private static bool BlankIsUnsent(string? helper) =>
        helper is "GidN" or "IntN" or "DblN" or "BoolN" or "TryGuid" or "TryDate";

    internal static CsExpression Omitted(
        CsExpression args, CsExpression source, IEnumerable<string> names, string? helper) =>
        args.Member("Omitted").Call(new[] { source, Cs.Literal(BlankIsUnsent(helper)) }
            .Concat(names.Select(name => (CsExpression)Cs.Literal(name))).ToArray());

    internal static CsStatement[] MemberSent(
        CsExpression args, IPropertySymbol member, bool systemTextJson, string? helper)
    {
        if (member.Name.Length != 0 || !AsksSent(member, systemTextJson)) return [];
        var name = Casing.Camel(member.Name);
        var omitted = "__omitted" + member.Name;
        var path = Cs.Binary(CsOperator.Add, Cs.Id("__path"), Cs.Literal("."));
        return
        [
            Cs.If(
                Gen.Is(Omitted(args, Cs.Id("__el"), [name], helper), Gen.Capture(omitted)),
                Cs.Body(
                    Gen.Assign("__err", Cs.Binary(CsOperator.Add, path, Cs.Id(omitted))),
                    Cs.Return(Cs.Literal(false)))),
        ];
    }

    internal static CsStatement[] Blank(
        CsExpression args, IReadOnlyList<string> names, string helper, bool demanded,
        Func<CsExpression, CsExpression> answer)
    {
        if (!demanded || !BlankIsUnsent(helper)) return [];
        var sent = new CsExpression[] { Cs.Id("__a") }.Concat(names.Select(name => Cs.Literal(name))).ToArray();
        return
        [
            Cs.If(
                args.Member("OnlyEmpty").Call(sent),
                Cs.Body(Cs.Return(answer(Cs.Literal(string.Join(" or ", names) + " is required"))))),
        ];
    }

    internal static CsStatement Member(CsExpression args, string name, string helper)
    {
        var path = Cs.Binary(CsOperator.Add, Cs.Id("__path"), Cs.Literal("."));
        return Cs.If(
            Unread(args, Cs.Id("__el"), name, MemberForm(helper), Gen.Out(Cs.Id("__err"))),
            Cs.Body(
                Gen.Assign("__err", Cs.Binary(CsOperator.Add, path, Cs.Id("__err"))),
                Cs.Return(Cs.Literal(false))));
    }

    internal static string RequiredRefusal(IReadOnlyList<string> names, string helper)
    {
        var form = MemberForm(helper);
        var word = form == "uuid" ? "guid" : form == "integer" ? "int" : form;
        return $"{string.Join(" or ", names)} must be a valid {word}";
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

    private static string MemberForm(string helper) => helper switch
    {
        "BoolN" => "boolean",
        "Str" => "string",
        _ => ParsedForm(helper)!,
    };
}
