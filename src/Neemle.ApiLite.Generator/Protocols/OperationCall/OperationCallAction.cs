using System.Collections.Generic;
using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

internal static class OperationCallAction
{
    internal const string UniqueViolationText = "a record with these values already exists";

    internal static IEnumerable<CsStatement> Statements(ApiLiteBindings bindings, OperationCallModel call)
    {
        var action = Called(call);
        var run = new[]
        {
            Cs.Var("__o", EndpointEmit.ActionCall(action)),
            OperationCallAnswer.Failure(bindings, call.Mask),
            OperationCallAnswer.Value(call.ResultType),
        };
        var caught = bindings.UniqueViolationCatch.Length == 0 ? run : [Caught(bindings.UniqueViolationCatch, run)];
        return [EndpointEmit.Controller(action), .. caught];
    }

    private static EndpointAction Called(OperationCallModel call)
    {
        var tokens = Enumerable.Repeat(Cs.Id("__ct"), call.Action.Tokens).ToArray();
        return new EndpointAction(
            "", "", call.Action.Method, call.Authorize, null, null, call.Action.Controller, call.Action.Dependencies,
            [], tokens, null, null);
    }

    private static CsStatement Caught(string clause, CsStatement[] run)
    {
        var status = OperationCallAnswer.Statuses.Member("Conflict");
        var conflict = Cs.Body(OperationCallAnswer.Refusal(status, Cs.Literal(UniqueViolationText)));
        return Cs.Try(Cs.Body(run), new Values<CsCatch>(new[] { EndpointEmit.Catch(clause, conflict) }));
    }
}
