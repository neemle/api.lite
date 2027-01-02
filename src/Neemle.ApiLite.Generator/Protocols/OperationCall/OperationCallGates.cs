using System.Collections.Generic;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

internal static class OperationCallGates
{
    internal static IEnumerable<CsStatement> Statements(
        ApiLiteBindings bindings, EndpointAction action, ArgumentSource source, Operation.RefusalMask? mask)
    {
        GateQuestions.Refusal denied = () => [OperationCallAnswer.Denied(mask)];
        return GateQuestions.InOrder(
            Gates(action, source, denied),
            [Admission(bindings, denied)],
            EndpointEmit.Permission(action, denied));
    }

    private static IEnumerable<CsStatement> Gates(
        EndpointAction action, ArgumentSource source, GateQuestions.Refusal denied)
    {
        if (action is { Authorize: true, KeyDefault: null, Hook: { } hook }
            && ModelHooks.Kind(hook.Own.IdType) == IdKind.Text)
            yield return Required(hook.Own.Token, source);
        foreach (var statement in EndpointEmit.Gates(action, source, denied)) yield return statement;
    }

    internal static CsStatement Required(string token, ArgumentSource source)
    {
        var missing = EndpointEmit.Global("System.String").Member("IsNullOrEmpty").Call(source.RouteText(token));
        return EndpointEmit.Refuse(missing, $"route parameter '{token}' is required", source);
    }

    private static CsStatement Admission(ApiLiteBindings bindings, GateQuestions.Refusal denied) =>
        EndpointEmit.Admission(
            bindings,
            [Cs.If(EndpointEmit.Unanswered, Cs.Body(denied())), OperationCallAnswer.StageAnswered]);
}
