using System.Collections.Generic;
using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

internal static class ValidationEmit
{
    private static CsStatement Refuse(CsExpression condition, string message) =>
        Cs.If(condition, Cs.Body(Cs.Return(Cs.Literal(message))));

    private static CsExpression Str(string method, CsExpression arg) => CsEmit.TypeReference("string").Member(method).Call(arg);

    private static IEnumerable<CsStatement> Checks(string prop, string kind, int n)
    {
        var p = Cs.Id("d").Member(prop);
        var lengthOrZero = CsEmit.Parenthesized(Cs.Binary(CsOperator.Coalesce, CsEmit.ConditionalMember(p, "Length"), Cs.Literal(0)));
        switch (kind)
        {
            case "required":
                yield return Refuse(Str("IsNullOrWhiteSpace", p), prop + " is required");
                break;
            case "required-value":
                yield return Refuse(Cs.Binary(CsOperator.Equal, p, CsEmit.Default()), prop + " is required");
                break;
            case "required-null":
                yield return Refuse(CsEmit.IsNull(p), prop + " is required");
                break;
            case "required-nullable":
                yield return Refuse(
                    Cs.Binary(CsOperator.OrElse, CsEmit.IsNull(p), Cs.Binary(CsOperator.Equal, p.Member("Value"), CsEmit.Default())),
                    prop + " is required");
                break;
        }
        // A second switch: one over seven strings is compiled to a hash of the key, which no kind written by the model
        // can fail to match.
        switch (kind)
        {
            case "email":
                yield return Refuse(
                    Cs.Binary(
                        CsOperator.AndAlso,
                        Cs.Unary(CsOperator.Not, Str("IsNullOrEmpty", p)),
                        Cs.Unary(CsOperator.Not, p.Member("Contains").Call(Cs.Literal('@')))),
                    prop + " must be a valid email");
                break;
            case "min":
                yield return Refuse(
                    Cs.Binary(CsOperator.LessThan, lengthOrZero, Cs.Literal(n)),
                    prop + " must be at least " + n + " characters");
                break;
            case "max":
                yield return Refuse(
                    Cs.Binary(CsOperator.GreaterThan, lengthOrZero, Cs.Literal(n)),
                    prop + " must be at most " + n + " characters");
                break;
        }
    }

    internal static string Render((string TypeFull, (string Prop, string Kind, int N)[] Rules)[] types)
    {
        var cls = CsEmit.Document("Neemle.ApiLite.Validation").Class("GeneratedValidation").Internal().Static();
        foreach (var t in types)
        {
            var statements = t.Rules.SelectMany(r => Checks(r.Prop, r.Kind, r.N)).ToList();
            statements.Add(Cs.Return(Cs.Literal(null)));
            cls = cls.Method(Cs.Nullable(Cs.Type<string>()), "Validate").Public().Static()
                .Parameter(Cs.Type("global::" + t.TypeFull), "d").Body(statements.ToArray()).End();
        }

        return cls.End().Render();
    }
}
