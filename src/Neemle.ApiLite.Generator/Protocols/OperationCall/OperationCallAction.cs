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

    internal static CsStatement Controller(OperationCallModel call) =>
        Cs.Var("__c", McpToolEmit.New(
            EndpointEmit.GlobalType(call.Action.Controller), [.. call.Action.Dependencies.Select(Service)]));

    internal static CsExpression Service(string type) =>
        McpToolEmit.Generic(
            EndpointEmit.Ctx.Member("RequestServices").Member("GetRequiredService"), EndpointEmit.GlobalType(type))
            .Call();

    internal static IEnumerable<CsStatement> Invoke(ApiLiteBindings bindings, OperationCallModel call)
    {
        var tokens = Enumerable.Repeat(Cs.Id("__ct"), call.Action.Tokens).ToArray();
        var run = new[]
        {
            Cs.Var("__o", Cs.Id("__c").Member(call.Action.Method).Call(tokens).Await()),
            OperationCallAnswer.Failure(bindings, call.Mask),
            OperationCallAnswer.Value(call.ResultType),
        };
        return bindings.UniqueViolationCatch.Length == 0 ? run : [Caught(bindings.UniqueViolationCatch, run)];
    }

    private static CsStatement Caught(string clause, CsStatement[] run)
    {
        var conflict = Cs.Body(OperationCallAnswer.Refusal("Conflict", Cs.Literal(UniqueViolationText)));
        return Cs.Try(Cs.Body(run), new Values<CsCatch>(new[] { EndpointEmit.Catch(clause, conflict) }));
    }
}
