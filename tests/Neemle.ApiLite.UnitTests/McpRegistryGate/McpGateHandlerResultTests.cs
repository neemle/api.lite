using Xunit;
using Static = Neemle.ApiLite.Tests.McpSecurityFixtures;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpGateHandlerResultTests
{
    private const string Failed = """{"jsonrpc":"2.0","id":2,"result":{"isError":true,"content":""" +
        """[{"type":"text","text":"Tool execution failed"}]}}""";

    private static McpRuntimeTool Returning(Func<McpToolInvocation, Task<string>> handler) =>
        new(new McpToolSpec("rt.tool", "runtime", []), null, new McpToolSecurity(McpToolAccess.Public), handler);

    [Theory(DisplayName = "[SEC][UC-047] a handler that returns null, an empty text or a null task answers the same "
                          + "generic tool error as a throw: no text from the handler, no HTTP failure")]
    [InlineData("null")]
    [InlineData("empty")]
    [InlineData("nulltask")]
    [InlineData("throw")]
    public void A_missing_answer_is_the_generic_failure(string mode)
    {
        var rig = new McpGateRig();
        rig.Registry.Add(Returning(mode switch
        {
            "null" => _ => Task.FromResult<string>(null!),
            "empty" => _ => Task.FromResult(""),
            "nulltask" => _ => null!,
            _ => _ => throw new InvalidOperationException("secret-detail"),
        }));

        var wire = rig.Raw("rt.tool", McpGateRig.User);

        Assert.Equal(Failed, wire);
        Assert.DoesNotContain("secret-detail", wire);
    }

    [Fact(DisplayName = "[SEC][UC-047] an empty answer of a handler is not the stage's 'answered itself': the "
                        + "stage's own answer stays an empty text with the response left to the stage")]
    public void The_empty_answer_is_reserved_for_the_stage()
    {
        var rig = new McpGateRig();
        rig.Registry.Add(Returning(call => Task.FromResult(McpWire.ToolText(call.RpcId, "ok"))));
        Static.StageAnswer = ctx =>
        {
            ctx.Response.StatusCode = 429;
            return false;
        };

        var wire = rig.Raw("rt.tool", McpGateRig.User);

        Assert.Equal("", wire);
        Assert.Equal(429, rig.Http.Response.StatusCode);
        Assert.Equal(0, rig.Http.Response.Body.Length);
    }

    [Fact(DisplayName = "[SEC][UC-047] a handler's own answer is returned as it is")]
    public void A_real_answer_passes_through()
    {
        var rig = new McpGateRig();
        rig.Registry.Add(Returning(call => Task.FromResult(McpWire.ToolText(call.RpcId, "ok"))));

        var answer = rig.Call("rt.tool", null);

        Assert.False(answer.IsError);
        Assert.Equal("ok", answer.Text);
    }
}
