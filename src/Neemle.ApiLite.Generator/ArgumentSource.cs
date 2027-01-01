using System;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

internal sealed record ArgumentSource(
    Func<string, CsExpression> RouteText, Func<ModelHookPlan, CsExpression> GateHeldId, CsExpression Query,
    ArgumentSource.CallerValues Caller, ArgumentSource.Refusal Refuse)
{
    internal sealed record CallerValues(CsExpression User, CsExpression Pat);

    internal delegate CsStatement[] Refusal(string text);
}
