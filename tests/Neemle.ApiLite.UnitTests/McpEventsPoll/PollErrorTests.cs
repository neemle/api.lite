using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.PollRig;
using static Neemle.ApiLite.Tests.PollWire;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PollErrorTests
{
    private static readonly McpToolSecurity Refusing = new(McpToolAccess.Public, _ => Task.FromResult(false));

    private static PollRig Sourced(Func<McpEventRead, McpEventBatch> read) =>
        new(services: services => services.AddSingleton<IMcpEventSource>(new PollSource(read)));

    [Theory(DisplayName = "[SEC][UC-045] [APIL-111 AC3] arguments that are no object, too large, too deep, with a "
                          + "member twice or with ill-formed text answer -32602 and echo nothing")]
    [InlineData("[\"secret\"]", "is not an object")]
    [InlineData("\"secret\"", "is not an object")]
    [InlineData("5", "is not an object")]
    [InlineData("{\"a\":\"secretxxx\"}", "is over 16 bytes")]
    [InlineData("{\"a\":{\"b\":{}}}", "is nested over 2 levels")]
    [InlineData("{\"a\":1,\"a\":2}", "holds a member name twice")]
    [InlineData("{\"a\":\"\\ud800\"}", "is not well-formed text")]
    public async Task Refused_arguments(string arguments, string reason)
    {
        using var rig = Bounded();

        var reply = await rig.PollAsync(Params(more: "\"arguments\":" + arguments));

        Assert.Equal(400, reply.Status);
        GoldenJson.AssertByteExact(Failure(-32602, "Invalid params: arguments " + reason), reply.Body);
    }

    [Theory(DisplayName = "[UC-045] [APIL-111 AC3] arguments at the byte and depth bounds are accepted")]
    [InlineData("{\"a\":\"xxxxxxxx\"}")]
    [InlineData("{\"a\":{}}")]
    [InlineData("{}")]
    public async Task Arguments_at_the_bound(string arguments)
    {
        using var rig = Bounded();

        var reply = await rig.PollAsync(Params(more: "\"arguments\":" + arguments));

        Assert.Empty(Ids(reply.Body));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-111 AC3] the application's source refuses arguments its schema does not "
                        + "admit: -32602 with its own message")]
    public async Task A_source_refusal()
    {
        using var rig = Sourced(
            _ => throw new McpEventRefusedException("arguments", "Invalid params: arguments lack region"));

        var reply = await rig.PollAsync(Params());

        Assert.Equal(400, reply.Status);
        GoldenJson.AssertByteExact(Failure(-32602, "Invalid params: arguments lack region"), reply.Body);
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-111 AC3] any other source failure, and an answer that cannot be "
                          + "written, is -32603 Internal error with no exception text")]
    [InlineData("throws")]
    [InlineData("cancels")]
    [InlineData("no batch")]
    [InlineData("no events")]
    [InlineData("no occurrence")]
    [InlineData("no data")]
    public async Task A_source_failure(string failure)
    {
        using var rig = Sourced(_ => Broken(failure));

        var reply = await rig.PollAsync(Params());

        Assert.Equal(200, reply.Status);
        GoldenJson.AssertByteExact(Failure(-32603, "Internal error"), reply.Body);
    }

    [Fact(DisplayName = "[UC-045] [APIL-111 AC3] an aborted request is not answered as a source failure: the "
                        + "cancellation propagates")]
    public async Task An_aborted_request_rethrows()
    {
        using var rig = new PollRig();
        rig.Aborted = new CancellationToken(canceled: true);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => rig.PollAsync(Params()));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-111 AC3] an unknown name answers -32023 NotFound")]
    public async Task An_unknown_name()
    {
        using var rig = new PollRig();

        var reply = await rig.PollAsync(Params(name: "nothing"));

        Assert.Equal(200, reply.Status);
        GoldenJson.AssertByteExact(Failure(-32023, "NotFound"), reply.Body);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-111 AC3] a caller the application's checks refuse answers -32024 "
                        + "Forbidden")]
    public async Task A_refused_caller()
    {
        using var rig = new PollRig(security: Refusing);

        var reply = await rig.PollAsync(Params());

        Assert.Equal(200, reply.Status);
        GoldenJson.AssertByteExact(Failure(-32024, "Forbidden"), reply.Body);
    }

    [Fact(DisplayName = "[UC-045] [APIL-111 AC3] a type that does not offer Poll answers -32026 naming the delivery "
                        + "mode, and a refused caller is refused first")]
    public async Task A_type_without_poll()
    {
        using var open = new PollRig(delivery: McpEventDelivery.Push);
        using var closed = new PollRig(security: Refusing, delivery: McpEventDelivery.Push);

        var unsupported = await open.PollAsync(Params());
        var refused = await closed.PollAsync(Params());

        Assert.Equal(200, unsupported.Status);
        GoldenJson.AssertByteExact(NoDelivery("poll"), unsupported.Body);
        GoldenJson.AssertByteExact(Failure(-32024, "Forbidden"), refused.Body);
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-111 AC3] a params member of the wrong shape, or sent twice, answers "
                          + "-32602 naming it")]
    [InlineData(null, "params")]
    [InlineData("[]", "params")]
    [InlineData("{}", "name")]
    [InlineData("{\"name\":5}", "name")]
    [InlineData("{\"name\":\"orders\",\"cursor\":5}", "cursor")]
    [InlineData("{\"name\":\"orders\",\"cursor\":{}}", "cursor")]
    [InlineData("{\"name\":\"orders\"},\"params\":{\"name\":\"orders\"}", "params")]
    [InlineData("{\"name\":\"orders\",\"name\":\"orders\"}", "name")]
    [InlineData("{\"name\":\"orders\",\"arguments\":{\"region\":\"a\"},\"arguments\":{}}", "arguments")]
    [InlineData("{\"name\":\"orders\",\"cursor\":\"c\",\"cursor\":null}", "cursor")]
    [InlineData("{\"name\":\"orders\",\"maxEvents\":\"abc\",\"maxEvents\":5}", "maxEvents")]
    [InlineData("{\"name\":\"orders\",\"maxAgeMs\":\"abc\",\"maxAgeMs\":5}", "maxAgeMs")]
    public async Task A_wrong_shape(string? parameters, string member)
    {
        using var rig = new PollRig();

        var reply = await rig.PollAsync(parameters);

        Assert.Equal(400, reply.Status);
        GoldenJson.AssertByteExact(Failure(-32602, "Invalid params: " + member), reply.Body);
    }

    [Fact(DisplayName = "[UC-045] [APIL-111 AC3] the source is given the type, the arguments, the cursor, the bounds "
                        + "and the caller of the request")]
    public async Task The_read_carries_the_request()
    {
        var arguments = new List<string?>();
        var source = new PollSource(read =>
        {
            arguments.Add(read.Arguments?.GetRawText());
            return new McpEventBatch([], "next", false, false);
        });
        using var rig = new PollRig(services: services => services.AddSingleton<IMcpEventSource>(source));

        await rig.PollAsync(
            Params("held", "\"arguments\":" + RegionA + ",\"maxEvents\":7,\"maxAgeMs\":9", "ORDERS"));
        await rig.PollAsync(Params());

        var first = source.Reads[0];
        Assert.Equal((Orders, "held", 7), (first.Name, first.Cursor, first.MaxEvents!.Value));
        Assert.Equal(TimeSpan.FromMilliseconds(9), first.MaxAge);
        Assert.Equal(PollRig.User, first.Caller!.UserId);
        var second = source.Reads[1];
        Assert.Equal((null, null, null), ((string?)second.Cursor, second.MaxEvents, second.MaxAge));
        Assert.Equal([RegionA, "{}"], arguments);
    }

    private static PollRig Bounded() => new(options =>
    {
        options.EventArgumentsMaxBytes = 16;
        options.EventArgumentsMaxDepth = 2;
    });

    private static McpEventBatch Broken(string failure) => failure switch
    {
        "throws" => throw new InvalidOperationException("secret of the source"),
        "cancels" => throw new OperationCanceledException("secret of the source"),
        _ => BrokenBatches.Of(failure),
    };
}
