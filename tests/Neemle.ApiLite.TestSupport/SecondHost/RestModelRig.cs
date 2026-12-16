using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

internal sealed class RestModelRig(GateBuild build) : GateRigBase(build)
{
    public override string Surface => "REST";

    public override GateReply Call(string op, string? id = null, string? item = null, bool anonymous = false)
    {
        var services = BaseServices(anonymous ? null : CallerId.ToString());
        services.AddSingleton(Access.GetType(), Access);
        services.AddSingleton(AuditHost.GetType(), AuditHost);
        services.AddSingleton(typeof(IAdmissionStage), Build.Type(Shape.Stage));
        services.AddSingleton(typeof(IAuthorizer), Build.Type(Shape.Authorizer));
        var provider = services.BuildServiceProvider();
        var pattern = RouteOf(op);
        var endpoint = Endpoints(Build.Assembly, provider).Single(e => e.RoutePattern.RawText == pattern);
        HttpContext? context = null;
        var captured = InvokeAsync(endpoint, provider, Values(op, id, item), c => context = c).GetAwaiter().GetResult();
        return new GateReply(KindOf(captured), captured.StatusCode == 200, Describe(context), captured.Text);
    }

    private string RouteOf(string op) => op switch
    {
        "plain" => "plain",
        "rootperm" => "rootperm/{" + Shape.Root + "}/{item}",
        "keyperm" => "keyperm/{" + Shape.KeyToken + "}/{item}",
        "keyed" => "key/{" + Shape.KeyToken + "}",
        _ => op + "/{" + Token(op) + "}",
    };

    private Dictionary<string, string> Values(string op, string? id, string? item)
    {
        var values = new Dictionary<string, string>();
        if (Token(op).Length > 0) values[Token(op)] = id ?? "";
        if (item is not null) values["item"] = item;
        return values;
    }

    private static string KindOf(Captured captured) => captured.StatusCode switch
    {
        200 => "ok",
        401 => "unauthorized",
        403 => "forbidden",
        _ => "status-" + captured.StatusCode,
    };
}
