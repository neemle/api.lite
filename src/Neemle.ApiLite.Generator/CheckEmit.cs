using System.Collections.Generic;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

internal static class CheckEmit
{
    private const string ObsoleteWarnings = "CS0612, CS0618";

    private const string Text = "__checkText";

    internal static IEnumerable<CsStatement> Call(
        ValidationRule rule, CsExpression subject, CsExpression refusal,
        System.Func<CsExpression, CsStatement[]> refuse)
    {
        var call = CsEmit.TypeReference(rule.Args[0]).Member(rule.Args[1]).Call(NotNull(subject));
        yield return EndpointEmit.PragmaWarning(DirectiveAction.Disable, ObsoleteWarnings);
        yield return rule.Args[2] == CheckMethods.BoolForm
            ? Cs.If(Cs.Unary(CsOperator.Not, call), Cs.Body(refuse(refusal)))
            : Cs.Block(
                Cs.Var(Text, call),
                Cs.If(
                    Cs.Binary(CsOperator.NotEqual, Cs.Id(Text), Cs.Literal(null)),
                    Cs.Body(refuse(Cs.Id(Text)))));
        yield return EndpointEmit.PragmaWarning(DirectiveAction.Restore, ObsoleteWarnings);
    }

    private static CsExpression NotNull(CsExpression value) =>
        new CsExpression(ExpressionKind.NullForgiving, "", new Values<CsExpression>(new[] { value }));
}
