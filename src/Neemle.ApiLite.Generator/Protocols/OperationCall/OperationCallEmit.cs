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
            .Parameter(Cs.Type("global::Neemle.ApiLite.OperationRequest"), OperationCallSource.Request)
            .Parameter(Cs.Type("global::System.Threading.CancellationToken"), OperationCallArguments.Token)
            .Body(Steps(settings, call).ToArray()).End()
            .End().Render();

    private static IEnumerable<CsStatement> Steps(OperationCallReader.Settings settings, OperationCallModel call)
    {
        var plan = ModelHooks.Plan(call.Action, settings.Declarations);
        var source = OperationCallSource.For(call.Action);
        var action = Endpoint(call, plan, OperationCallArguments.Bind(call.Action, plan, source));
        return
        [
            .. OperationCallCaller.Statements(settings.Bindings, action, source),
            .. OperationCallGates.Statements(settings.Bindings, action, source, call.Mask),
            .. OperationCallSource.Lookup(call.Action),
            .. action.Bindings,
            .. OperationCallAction.Statements(settings.Bindings, action, call),
        ];
    }

    private static EndpointAction Endpoint(
        OperationCallModel call, ModelHookPlan? plan, List<ArgumentBinding.Bound> bound)
    {
        var action = call.Action;
        return new EndpointAction(
            action.Verb, action.Route, action.Name, action.Authorize, action.Permission,
            DenialAuditEntity.Filed(action, plan), call.Controller.Type, call.Controller.Dependencies,
            [.. bound.SelectMany(x => x.Statements)], [.. bound.Select(x => x.Argument)], null, null, Hook: plan)
        {
            Address = [.. bound.SelectMany(x => x.Address)],
            KeyDefault = ArgumentBinding.KeyDefault(action, plan),
        };
    }
}
