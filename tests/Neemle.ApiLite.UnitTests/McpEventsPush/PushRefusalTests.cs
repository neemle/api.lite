using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.PollWire;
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
    [InlineData("{\"name\":\"orders\"},\"params\":{\"name\":\"orders\"}", "params")]
    [InlineData("{\"name\":\"orders\",\"name\":\"orders\"}", "name")]
    [InlineData("{\"name\":\"orders\",\"arguments\":{\"region\":\"a\"},\"arguments\":{}}", "arguments")]
    [InlineData("{\"name\":\"orders\",\"cursor\":\"c\",\"cursor\":null}", "cursor")]
    [InlineData("{\"name\":\"orders\",\"maxAgeMs\":\"1\",\"maxAgeMs\":5}", "maxAgeMs")]
    [InlineData("{\"name\":\"orders\",\"heartbeatMs\":\"1\",\"heartbeatMs\":5}", "heartbeatMs")]
    public async Task Bad_params(string? parameters, string member) =>
        await Refused(new PushAsk(parameters), 400, Failure(-32602, "Invalid params: " + member));

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC6] arguments that are no object are -32602")]
    public async Task Bad_arguments() => await Refused(
        new PushAsk(Params(more: "\"arguments\":[]")), 400,
        Failure(-32602, "Invalid params: arguments is not an object"));

    [Theory(DisplayName = "[SEC][UC-045] [APIL-116 AC6] an Accept without text/event-stream is 406")]
    [InlineData("")]
    [InlineData("application/json")]
    [InlineData("text/event-stream;q=0")]
    public async Task Not_acceptable(string accept)
    {
        using var rig = new PushRig();

        var call = await rig.StartAsync(new PushAsk(Params()) { Accept = accept });

        Assert.Contains(McpSseBody.NotAcceptableText, await call.RefusedAsync(), StringComparison.Ordinal);
        Assert.Equal((406, 0), (call.Context.Response.StatusCode, rig.Budget.Taken));
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-116 AC6] an id a stream cannot carry is 400 -32600")]
    [InlineData("null")]
    [InlineData("true")]
    public async Task A_bad_id(string id) => await Refused(
        new PushAsk(Params()) { Id = id }, 400, InvalidRequest);

    [Theory(DisplayName = "[SEC][UC-045] [APIL-116 AC6] a missing, repeated or different Mcp-Name is 400 -32020")]
    [InlineData]
    [InlineData("orders", "orders")]
    [InlineData("other")]
    public async Task A_bad_name_header(params string[] names)
    {
        using var rig = new PushRig();
        var body = PollWire.Request(McpEventsStream.Method, Params());

        var reply = await EraRig.NamedAsync(
            rig.Poll.Services, McpEventsStream.Method, McpEventsStream.HandleAsync, body, names);

        Assert.Contains("\"code\":-32020", reply.Body, StringComparison.Ordinal);
        Assert.Equal((400, 0), (reply.Status, rig.Budget.Taken));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC6] an unknown name is -32023")]
    public async Task Unknown() => await Refused(
        new PushAsk(Params(name: "nothing")), 200, Failure(-32023, "NotFound"));

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC6] a refused caller is -32024")]
    public async Task Forbidden()
    {
        using var rig = new PushRig(security: new McpToolSecurity(McpToolAccess.Authenticated));

        var call = await rig.StartAsync(new PushAsk(Params()) { User = null });

        Assert.Equal(Failure(-32024, "Forbidden"), await call.RefusedAsync());
        Assert.Equal((200, 0), (call.Context.Response.StatusCode, rig.Budget.Taken));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC6] an admission stage that answered keeps its answer")]
    public async Task The_stage_answered()
    {
        var checks = new McpChecks { Denying = "stage", Answering = true };
        using var rig = new PushRig(services: services => services.AddSingleton<IAdmissionStage>(checks));

        var call = await rig.StartAsync(new PushAsk(Params()));

        Assert.Equal("slow down", await call.RefusedAsync());
        Assert.Equal((429, 0, 0), (call.Context.Response.StatusCode, call.Sink.Unread, rig.Budget.Taken));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC6] a type without Push is -32026")]
    public async Task No_push()
    {
        using var rig = new PushRig();
        rig.Registry.Apply([McpEventTypeChange.Remove(PollRig.Orders)]);
        rig.Registry.Add(EventsCoreFixtures.Type(PollRig.Orders, delivery: McpEventDelivery.Poll));

        var call = await rig.StartAsync(new PushAsk(Params()));

        Assert.Equal(NoDelivery("push"), await call.RefusedAsync());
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

        await RefusedByTheSource(services => services.AddSingleton<IMcpEventSource>(source), code, message);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC6] a source that cannot be resolved is -32603 as events/poll "
                        + "answers it, and keeps no slot")]
    public async Task The_source_cannot_be_resolved() => await RefusedByTheSource(
        services => services.AddSingleton<IMcpEventSource>(_ => throw new InvalidOperationException("secret")),
        -32603, "Internal error");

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

        var call = await rig.StartAsync(new PushAsk(Params()));

        Assert.Contains("\"code\":-32601", await call.RefusedAsync(), StringComparison.Ordinal);
        Assert.Equal((404, 0), (call.Context.Response.StatusCode, rig.Budget.Taken));
    }

    private static async Task RefusedByTheSource(Action<IServiceCollection> source, int code, string message)
    {
        using var rig = new PushRig(services: source);

        var call = await rig.StartAsync(new PushAsk(Params()));

        Assert.Equal(Failure(code, message), await call.RefusedAsync());
        Assert.Equal((code == -32602 ? 400 : 200, 0, 0), (call.Context.Response.StatusCode, rig.Streams.Count, rig.Budget.Taken));
        Assert.Equal("application/json", call.Context.Response.ContentType);
    }

    private static async Task Refused(PushAsk ask, int status, string body)
    {
        using var rig = new PushRig();

        var call = await rig.StartAsync(ask);

        Assert.Equal(body, await call.RefusedAsync());
        Assert.Equal((status, 0, 0), (call.Context.Response.StatusCode, rig.Streams.Count, rig.Budget.Taken));
    }
}
