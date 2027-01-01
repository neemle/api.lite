using System.Collections.Generic;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

internal static class OperationCallCaller
{
    internal static IEnumerable<CsStatement> Statements(
        ApiLiteBindings bindings, EndpointAction action, ArgumentSource source)
    {
        if (!action.Authorize) yield break;
        yield return EndpointEmit.Authentication;
        yield return Cs.If(CsEmit.IsNull(source.Caller.User), Cs.Body(OperationCallAnswer.Unauthenticated));
        if (CurrentUserEmit.Takes(bindings, action)) yield return CurrentUserEmit.Refusal(source);
        if (bindings.ActorEnter.Length > 0) yield return EndpointEmit.Actor(bindings);
    }
}
