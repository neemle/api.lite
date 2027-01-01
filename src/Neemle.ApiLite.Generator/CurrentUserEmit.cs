using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

internal static class CurrentUserEmit
{
    private const string Local = "__cu_guid";

    internal static readonly CsExpression Id = Cs.Id(Local);

    internal static bool Takes(ApiLiteBindings b, EndpointAction a) =>
        b.ActorEnter.Length > 0 || a.CallArgs.Contains(Id) || a.Hook is { } hook && HookTakes(a, hook);

    internal static CsStatement Refusal(ArgumentSource source) => EndpointEmit.Refuse(
        Cs.Unary(CsOperator.Not, EndpointEmit.Attempt("System.Guid", Local, source.Caller.User)),
        ValidationResponse.CurrentUserNotGuid, source);

    private static bool HookTakes(EndpointAction a, ModelHookPlan hook) =>
        hook.Question is not null
        || a.Permission is not null && (hook.Root.Methods.Permission is not null || a.DenialAudit is not null);
}
