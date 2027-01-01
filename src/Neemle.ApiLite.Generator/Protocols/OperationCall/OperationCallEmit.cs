using System.Collections.Generic;
using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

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

    private static IEnumerable<CsStatement> Steps(ApiLiteBindings bindings, OperationCallModel call) =>
    [
        .. OperationCallCaller.Statements(bindings, call),
        .. OperationCallAction.Statements(bindings, call),
    ];
}
