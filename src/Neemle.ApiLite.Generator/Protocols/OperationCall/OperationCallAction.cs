using System.Collections.Generic;
using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

// The controller, constructed as the REST endpoint constructs it, the action with the call's token, and what it
// answered. The host's unique-violation catch covers what REST's covers: the action and the writing of its value.
internal static class OperationCallAction
{
    // The text of the REST endpoint's 409; a test holds the two equal.
    internal const string UniqueViolationText = "a record with these values already exists";

    // The controller first, then the action on it.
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

    // The action as the endpoint's writer takes one: its controller, its name and what it is handed. Only those are
    // read by the two statements the call shares with the endpoint.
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
