using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-89 (B4a): McpHost.Dispatch gains an overload that takes the request's CancellationToken. A host written against
// the old signature keeps working; the token is the RequestAborted of the request that carries the call. The generated
// tools are not given it by this leaf (APIL-170).
[Trait("Layer", "Unit")]
public sealed class McpCancellationDispatchTests
{
    private static async Task<string> CallAsync(McpHost host, string tool, IServiceProvider? services)
    {
        var request = JsonDocument.Parse(
            $$$"""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"{{{tool}}}","arguments":{} }}""")
            .RootElement;
        return await host.AnswerAsync(
            "tools/call", request, "1", new McpCaller(null), services!, new ApiLiteOptions());
    }

    private static string Text(string answer)
    {
        using var document = JsonDocument.Parse(answer);
        return document.RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!;
    }

    private static IServiceProvider ServicesOf(CancellationToken aborted) =>
        new ServiceCollection()
            .AddSingleton<IHttpContextAccessor>(
                new HttpContextAccessor { HttpContext = new DefaultHttpContext { RequestAborted = aborted } })
            .BuildServiceProvider();

    [Fact(DisplayName = "[APIL-89] a host that overrides only the old Dispatch signature still receives its calls")]
    public async Task A_host_of_the_old_signature_still_receives_its_calls()
    {
        var trace = new CancellationTrace();

        var answer = await CallAsync(new CancellationHosts.OldOnly(trace), CancellationHosts.OldTool, null);

        Assert.Equal("old old_tool", Text(answer));
        Assert.Equal(["old:old_tool"], trace.Entered);
    }

    [Fact(DisplayName = "[APIL-89] a host that overrides the new overload receives the token of the request, and "
                        + "the token follows the request's cancellation")]
    public async Task A_host_of_the_new_overload_receives_the_request_token()
    {
        using var aborted = new CancellationTokenSource();
        var trace = new CancellationTrace();

        var answer = await CallAsync(
            new CancellationHosts.NewOnly(trace), CancellationHosts.NewTool, ServicesOf(aborted.Token));

        Assert.Equal("new new_tool", Text(answer));
        Assert.Equal(["new:new_tool"], trace.Entered);
        Assert.Equal(aborted.Token, trace.Token);
        Assert.False(trace.Token!.Value.IsCancellationRequested);
        aborted.Cancel();
        Assert.True(trace.Token.Value.IsCancellationRequested);
    }

    [Fact(DisplayName = "[APIL-89] one host with both overrides: the new one takes its tool, the old one is reached "
                        + "through the default body of the new")]
    public async Task Both_orders_work_in_one_host()
    {
        using var aborted = new CancellationTokenSource();
        var trace = new CancellationTrace();
        var host = new CancellationHosts.Both(trace);
        var services = ServicesOf(aborted.Token);

        Assert.Equal("new new_tool", Text(await CallAsync(host, CancellationHosts.NewTool, services)));
        Assert.Equal("old old_tool", Text(await CallAsync(host, CancellationHosts.OldTool, services)));

        Assert.Equal(["new:new_tool", "old:old_tool"], trace.Entered);
        Assert.Equal(aborted.Token, trace.Token);
    }

    [Fact(DisplayName = "[APIL-89] a host that overrides the new overload only is not reached through the old one: "
                        + "an unknown name is still -32601")]
    public async Task An_unrouted_name_is_still_unknown()
    {
        var answer = await CallAsync(new CancellationHosts.Both(new CancellationTrace()), "absent", null);

        using var document = JsonDocument.Parse(answer);
        Assert.Equal(-32601, document.RootElement.GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact(DisplayName = "[APIL-89] without a request to read (no services, no accessor, an accessor holding no "
                        + "context) the token is the default one and never cancelled")]
    public async Task Without_a_request_the_token_is_the_default()
    {
        var accessorWithoutContext = new ServiceCollection()
            .AddSingleton<IHttpContextAccessor>(new HttpContextAccessor())
            .BuildServiceProvider();
        IServiceProvider?[] none = [null, new ServiceCollection().BuildServiceProvider(), accessorWithoutContext];

        foreach (var services in none)
        {
            var trace = new CancellationTrace();
            await CallAsync(new CancellationHosts.NewOnly(trace), CancellationHosts.NewTool, services);
            Assert.Equal(default(CancellationToken), trace.Token!.Value);
            Assert.False(trace.Token.Value.CanBeCanceled);
        }
    }

    [Fact(DisplayName = "[APIL-89] McpToolInvocation carries the token as its last member and is built without it "
                        + "as before")]
    public void The_invocation_carries_the_token()
    {
        using var aborted = new CancellationTokenSource();
        using var arguments = JsonDocument.Parse("{}");
        var services = new ServiceCollection().BuildServiceProvider();
        var caller = new McpCaller(null);

        var without = new McpToolInvocation("t", services, caller, "1", arguments.RootElement);
        var with = new McpToolInvocation("t", services, caller, "1", arguments.RootElement, aborted.Token);

        Assert.Equal(default, without.CancellationToken);
        Assert.Equal(aborted.Token, with.CancellationToken);
    }
}
