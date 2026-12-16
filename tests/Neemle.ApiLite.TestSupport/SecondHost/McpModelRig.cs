using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite.Tests;

internal sealed class McpModelRig(GateBuild build) : GateRigBase(build)
{
    public override string Surface => "MCP";

    public override GateReply Call(string op, string? id = null, string? item = null, bool anonymous = false)
    {
        var context = new DefaultHttpContext();
        var services = new ServiceCollection();
        services.AddSingleton(Access.GetType(), Access);
        services.AddSingleton(AuditHost.GetType(), AuditHost);
        services.AddSingleton(typeof(IAdmissionStage), Build.Type(Shape.Stage));
        services.AddSingleton(typeof(IAuthorizer), Build.Type(Shape.Authorizer));
        services.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = context });
        var provider = services.BuildServiceProvider();
        var ran = Ran();
        var wire = Build.Registration!.Create(provider)
            .AnswerAsync(
                "tools/call", Request(op, id, item), "2", new McpCaller(anonymous ? null : CallerId.ToString()),
                provider, new ApiLiteOptions())
            .GetAwaiter().GetResult();
        return new GateReply(KindOf(wire), Ran() > ran, Describe(context), wire);
    }

    private int Ran() => (int)Build.Type(Shape.Key + "Mcp.Act").GetField("Ran")!.GetValue(null)!;

    private JsonElement Request(string op, string? id, string? item)
    {
        var arguments = new Dictionary<string, string>();
        if (Token(op).Length > 0) arguments[Token(op)] = id ?? "";
        if (item is not null) arguments["item"] = item;
        var text = JsonSerializer.Serialize(new
        {
            jsonrpc = "2.0",
            id = 2,
            method = "tools/call",
            @params = new { name = op, arguments },
        });
        using var request = JsonDocument.Parse(text);
        return request.RootElement.Clone();
    }

    private static string KindOf(string wire)
    {
        if (wire.Length == 0) return "silent";
        using var document = JsonDocument.Parse(wire);
        if (!document.RootElement.TryGetProperty("result", out var result)) return "protocol-error";
        if (!result.TryGetProperty("isError", out var flag) || !flag.GetBoolean()) return "ok";
        return result.TryGetProperty("structuredContent", out var structured)
            && structured.TryGetProperty("kind", out var kind) ? kind.GetString()!.ToLowerInvariant() : "error";
    }
}
