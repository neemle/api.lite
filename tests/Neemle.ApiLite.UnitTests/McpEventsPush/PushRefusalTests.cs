using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.PushRig;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PushRefusalTests
{
    [Theory(DisplayName = "[SEC][UC-045] [APIL-116 AC6] bad params are -32602 naming the member")]
    [InlineData(null, "params")]
    [InlineData("{\"name\":5}", "name")]
    [InlineData("{\"name\":\"orders\",\"cursor\":5}", "cursor")]
    [InlineData("{\"name\":\"orders\",\"maxAgeMs\":\"1\"}", "maxAgeMs")]
    public async Task Bad_params(string? parameters, string member) =>
        await Refused(new PushAsk(parameters), 200, PollRig.Failure(-32602, "Invalid params: " + member));

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC6] arguments that are no object are -32602")]
    public async Task Bad_arguments() => await Refused(
        new PushAsk(PollRig.Params(more: "\"arguments\":[]")), 200,
        PollRig.Failure(-32602, "Invalid params: arguments is not an object"));

    [Theory(DisplayName = "[SEC][UC-045] [APIL-116 AC6] an Accept without text/event-stream is 406")]
    [InlineData("")]
    [InlineData("application/json")]
    [InlineData("text/event-stream;q=0")]
    public async Task Not_acceptable(string accept)
    {
        using var rig = new PushRig();

        var call = await rig.StartAsync(new PushAsk(PollRig.Params()) { Accept = accept });

        Assert.Contains(McpSseBody.NotAcceptableText, await call.RefusedAsync(), StringComparison.Ordinal);
        Assert.Equal((406, 0), (call.Context.Response.StatusCode, rig.Budget.Taken));
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-116 AC6] an id a stream cannot carry is 400 -32600")]
    [InlineData("null")]
    [InlineData("true")]
    public async Task A_bad_id(string id) => await Refused(
        new PushAsk(PollRig.Params()) { Id = id }, 400,
        "{\"jsonrpc\":\"2.0\",\"id\":null,\"error\":{\"code\":-32600,\"message\":\"Invalid Request\"}}");

    [Theory(DisplayName = "[SEC][UC-045] [APIL-116 AC6] a missing, repeated or different Mcp-Name is 400 -32020")]
    [InlineData]
    [InlineData("orders", "orders")]
    [InlineData("other")]
    public async Task A_bad_name_header(params string[] names)
    {
        using var rig = new PushRig();

        var call = await rig.StartAsync(new PushAsk(PollRig.Params()) { Names = names });

        Assert.Contains("\"code\":-32020", await call.RefusedAsync(), StringComparison.Ordinal);
        Assert.Equal((400, 0), (call.Context.Response.StatusCode, rig.Budget.Taken));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC6] an unknown name is -32023")]
    public async Task Unknown() => await Refused(
        new PushAsk(PollRig.Params(name: "nothing")) { Names = ["nothing"] }, 200, PollRig.Failure(-32023, "NotFound"));

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC6] a refused caller is -32024")]
    public async Task Forbidden()
    {
        using var rig = new PushRig(security: new McpToolSecurity(McpToolAccess.Authenticated));

        var call = await rig.StartAsync(new PushAsk(PollRig.Params()) { User = null });

        Assert.Equal(PollRig.Failure(-32024, "Forbidden"), await call.RefusedAsync());
        Assert.Equal((200, 0), (call.Context.Response.StatusCode, rig.Budget.Taken));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC6] an admission stage that answered keeps its answer")]
    public async Task The_stage_answered()
    {
        var stage = new StubStage(async () =>
        {
            var response = new HttpContextAccessor().HttpContext!.Response;
            response.StatusCode = StatusCodes.Status429TooManyRequests;
            await response.Body.WriteAsync("slow down"u8.ToArray());
            return false;
        });
        using var rig = new PushRig(services: services => services.AddSingleton<IAdmissionStage>(stage));

        var call = await rig.StartAsync(new PushAsk(PollRig.Params()));

        Assert.Equal("slow down", await call.RefusedAsync());
        Assert.Equal((429, 0, 0), (call.Context.Response.StatusCode, call.Sink.Unread, rig.Budget.Taken));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC6] a type without Push is -32026")]
    public async Task No_push()
    {
        using var rig = new PushRig();
        rig.Registry.Apply([McpEventTypeChange.Remove(PollRig.Orders)]);
        rig.Registry.Add(EventsCoreFixtures.Type(PollRig.Orders, delivery: McpEventDelivery.Poll));

        var call = await rig.StartAsync(new PushAsk(PollRig.Params()));

        Assert.Equal(
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"error\":{\"code\":-32026,\"message\":\"Unsupported\","
            + "\"data\":{\"feature\":\"deliveryMode\",\"value\":\"push\"}}}",
            await call.RefusedAsync());
        Assert.Equal(0, rig.Budget.Taken);
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-116 AC6] a source that fails the first read answers plain JSON and "
                          + "keeps no slot")]
    [InlineData(true, -32602, "Invalid params: cursor")]
    [InlineData(false, -32603, "Internal error")]
    public async Task The_first_read_fails(bool refuses, int code, string message)
    {
        var source = new PollSource(_ => throw (refuses
            ? McpEventRefusedException.Invalid("cursor")
            : new InvalidOperationException("secret")));
        using var rig = new PushRig(services: services => services.AddSingleton<IMcpEventSource>(source));

        var call = await rig.StartAsync(new PushAsk(PollRig.Params()));

        Assert.Equal(PollRig.Failure(code, message), await call.RefusedAsync());
        Assert.Equal((200, 0, 0), (call.Context.Response.StatusCode, rig.Streams.Count, rig.Budget.Taken));
        Assert.Equal("application/json", call.Context.Response.ContentType);
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-116 AC6] with Events off or in the legacy era the method is -32601")]
    [InlineData(false, McpEras.Both)]
    [InlineData(true, McpEras.Legacy)]
    public async Task Not_offered(bool events, McpEras eras)
    {
        using var rig = new PushRig(options =>
        {
            options.Events = events;
            options.Eras = eras;
        });

        var call = await rig.StartAsync(new PushAsk(PollRig.Params()));

        Assert.Contains("\"code\":-32601", await call.RefusedAsync(), StringComparison.Ordinal);
        Assert.Equal((404, 0), (call.Context.Response.StatusCode, rig.Budget.Taken));
    }

    private static async Task Refused(PushAsk ask, int status, string body)
    {
        using var rig = new PushRig();

        var call = await rig.StartAsync(ask);

        Assert.Equal(body, await call.RefusedAsync());
        Assert.Equal((status, 0, 0), (call.Context.Response.StatusCode, rig.Streams.Count, rig.Budget.Taken));
    }
}
