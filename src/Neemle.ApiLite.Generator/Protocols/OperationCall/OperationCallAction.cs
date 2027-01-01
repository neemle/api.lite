using System.Collections.Generic;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

internal static class OperationCallAction
{
    internal const string UniqueViolationText = "a record with these values already exists";

    internal static IEnumerable<CsStatement> Statements(
        ApiLiteBindings bindings, EndpointAction action, OperationCallModel call)
    {
        var run = new[]
        {
            Cs.Var("__o", EndpointEmit.ActionCall(action)),
            OperationCallAnswer.Failure(bindings, call.Mask),
            OperationCallAnswer.Value(call.ResultType),
        };
        var caught = bindings.UniqueViolationCatch.Length == 0 ? run : [Caught(bindings.UniqueViolationCatch, run)];
        return [EndpointEmit.Controller(action), .. caught];
    }

    private static CsStatement Caught(string clause, CsStatement[] run)
    {
        var status = OperationCallAnswer.Statuses.Member("Conflict");
        var conflict = Cs.Body(OperationCallAnswer.Refusal(status, Cs.Literal(UniqueViolationText)));
        return Cs.Try(Cs.Body(run), new Values<CsCatch>(new[] { EndpointEmit.Catch(clause, conflict) }));
    }
}
