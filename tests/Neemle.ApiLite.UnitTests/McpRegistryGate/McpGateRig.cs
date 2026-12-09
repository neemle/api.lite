using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Static = Neemle.ApiLite.Tests.McpSecurityFixtures;

namespace Neemle.ApiLite.Tests;

internal sealed class McpGateRig
{
    internal const string Needed = "items.write";
    internal const string User = "11111111-1111-1111-1111-111111111111";

    private const string Frame =
        """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"NAME","arguments":ARGS}}""";

    private readonly ServiceProvider provider;

    internal McpGateRig(bool authorizer = true, bool stage = true)
    {
        Static.Reset();
        Http = new DefaultHttpContext();
        Http.Response.Body = new MemoryStream();
        Registry = new InMemoryMcpToolRegistry(() => []);
        var services = new ServiceCollection();
        if (authorizer) services.AddSingleton<IAuthorizer, Static.Authorizer>();
        if (stage) services.AddSingleton<IAdmissionStage, Static.Stage>();
        services.AddSingleton<IPermissionDenialAudit, Static.Audit>();
        services.AddSingleton<ITenantAccess, Static.TenantAccessDouble>();
        services.AddSingleton<IMcpToolRegistry>(Registry);
        services.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = Http });
        provider = services.BuildServiceProvider();
    }

    internal DefaultHttpContext Http { get; }

    internal InMemoryMcpToolRegistry Registry { get; }

    internal static McpRuntimeTool Entry(
        string name, McpToolAccess access, Func<McpToolInvocation, Task<bool>>? gate = null) =>
        new(new McpToolSpec(name, "runtime " + name, []), null, new McpToolSecurity(access, gate), Ran);

    internal static Task<string> Ran(McpToolInvocation call)
    {
        Static.Ran++;
        Static.Reached("action");
        return Task.FromResult(McpWire.ToolText(call.RpcId, "ran"));
    }

    internal string[] Listed()
    {
        using var request = JsonDocument.Parse("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""");
        var wire = McpSecurityHarness.Fixture.Registration.Create(provider)
            .AnswerAsync("tools/list", request.RootElement.Clone(), "1", new McpCaller(null), provider,
                new ApiLiteOptions())
            .GetAwaiter().GetResult();
        using var document = JsonDocument.Parse(wire);
        return
        [
            .. document.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray()
                .Select(x => x.GetProperty("name").GetString()!),
        ];
    }

    internal McpSecurityHarness.Answer Call(string tool, string? caller, string arguments = "{}") =>
        McpSecurityHarness.Read(Raw(tool, caller, arguments));

    internal string Raw(string tool, string? caller, string arguments = "{}")
    {
        using var request = JsonDocument.Parse(Frame.Replace("NAME", tool).Replace("ARGS", arguments));
        return McpSecurityHarness.Fixture.Registration.Create(provider)
            .AnswerAsync("tools/call", request.RootElement.Clone(), "2", new McpCaller(caller), provider,
                new ApiLiteOptions())
            .GetAwaiter().GetResult();
    }
}
