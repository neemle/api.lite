using System.Collections.Generic;
using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

internal static class OperationCallEmit
{
    internal const string Method = "CallAsync";

    internal static string Render(OperationCallReader.Settings settings, OperationCallModel call) =>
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
            .Body(Steps(settings, call).ToArray()).End()
            .End().Render();

    private static IEnumerable<CsStatement> Steps(OperationCallReader.Settings settings, OperationCallModel call)
    {
        var action = Endpoint(settings.Declarations, call);
        var source = OperationCallSource.For(call.Action);
        return
        [
            .. OperationCallCaller.Statements(settings.Bindings, action, source),
            .. OperationCallGates.Statements(settings.Bindings, action, source, call.Mask),
            .. OperationCallAction.Statements(settings.Bindings, action, call),
        ];
    }

    private static EndpointAction Endpoint(ModelDeclarations declarations, OperationCallModel call)
    {
        var action = call.Action;
        var plan = ModelHooks.Plan(action, declarations);
        var tokens = Enumerable.Repeat(Cs.Id("__ct"), action.Params.Count).ToArray();
        return new EndpointAction(
            action.Verb, action.Route, action.Name, action.Authorize, action.Permission,
            DenialAuditEntity.Filed(action, plan), call.Controller.Type, call.Controller.Dependencies,
            [], tokens, null, null, Hook: plan);
    }
}
