using System.Collections.Generic;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

// Who calls an action that requires authentication, and the host's actor scope for that caller: the statements the REST
// endpoint starts with. The protocol ran the provider chain before the call, so the host's IAuthenticator answers as it
// does on REST; with no caller the action is not reached.
internal static class OperationCallCaller
{
    private const string Subject = "__uid";

    internal static IEnumerable<CsStatement> Statements(ApiLiteBindings bindings, OperationCallModel call)
    {
        if (!call.Authorize) yield break;
        var subject = Cs.Id(Subject);
        yield return Cs.Var(Subject, EndpointEmit.Service("Neemle.ApiLite.IAuthenticator")
            .Member("Authenticate").Call(EndpointEmit.Ctx));
        yield return Cs.If(CsEmit.IsNull(subject), Cs.Body(OperationCallAnswer.Refusal(
            OperationCallAnswer.Statuses.Member("Unauthenticated"),
            EndpointEmit.Global("Neemle.ApiLite.ApiHelpers").Member("UnauthorizedText"))));
        if (bindings.ActorEnter.Length == 0) yield break;
        var read = EndpointEmit.Attempt("System.Guid", "__cu_guid", subject);
        yield return Cs.If(Cs.Unary(CsOperator.Not, read), Cs.Body(OperationCallAnswer.Refusal(
            OperationCallAnswer.Statuses.Member("BadRequest"),
            Cs.Literal(ValidationResponse.CurrentUserNotGuid))));
        yield return new CsStatement(StatementKind.UsingDeclaration)
        {
            Resource = Cs.Var("__actor", Cs.RawExpression(bindings.ActorEnter).Call(CurrentUserEmit.Id)),
        };
    }
}
