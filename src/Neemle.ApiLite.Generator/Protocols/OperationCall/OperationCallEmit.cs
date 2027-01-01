using System.Collections.Generic;
using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

// The one file of a marked action's operation call (Architecture Decision v3 on APIL-144, D1): a method over REST's own
// request that runs the REST endpoint's steps in the endpoint's order and answers a CallResult. Every protocol that
// marks the action calls it. It is in REST's namespace with REST's usings, and names the context ctx as REST does, so
// that the host's actor scope and catch clause read here as they do there.
internal static class OperationCallEmit
{
    internal const string Method = "CallAsync";

    internal static string Render(ApiLiteBindings bindings, OperationCallModel call) =>
        CsEmit.Document(CsEmit.GeneratedNamespace)
            .Using("Microsoft.AspNetCore.Builder")
            .Using("Microsoft.AspNetCore.Http")
            .Using("Microsoft.AspNetCore.Routing")
            .Using("Microsoft.Extensions.DependencyInjection")
            .Class(call.ClassName).Internal().Static()
            .Method(
                Cs.Generic("global::System.Threading.Tasks.Task", Cs.Type(OperationCallAnswer.Type)), Method)
            .Internal().Static().Async()
            .Parameter(Cs.Type("global::Microsoft.AspNetCore.Http.HttpContext"), "ctx")
            .Parameter(Cs.Type("global::Neemle.ApiLite.OperationRequest"), "__request")
            .Parameter(Cs.Type("global::System.Threading.CancellationToken"), "__ct")
            .Body(Steps(bindings, call).ToArray()).End()
            .End().Render();

    // The endpoint's order. Between the actor scope and the controller come, each from a file of its own, the model
    // gates, the admission stage and the permission (APIL-238), then the route and query arguments (APIL-240), then the
    // body (APIL-239).
    private static IEnumerable<CsStatement> Steps(ApiLiteBindings bindings, OperationCallModel call) =>
    [
        .. OperationCallCaller.Statements(bindings, call),
        OperationCallAction.Controller(call),
        .. OperationCallAction.Invoke(bindings, call),
    ];
}
