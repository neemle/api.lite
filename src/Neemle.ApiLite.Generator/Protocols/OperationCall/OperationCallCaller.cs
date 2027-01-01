using System.Collections.Generic;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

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
