using Xunit;
using static Neemle.ApiLite.Tests.PollRig;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PollHeaderTests
{
    private const string Missing = "Missing or invalid header: Mcp-Name";
    private const string Mismatch = "Header does not match the request body: Mcp-Name";

    [Theory(DisplayName = "[SEC][UC-045] [APIL-111 AC10] a modern events/poll whose Mcp-Name header is missing, empty, "
                          + "repeated or differs from params.name answers 400 -32020")]
    [InlineData(new string[0], Missing)]
    [InlineData(new[] { "" }, Missing)]
    [InlineData(new[] { "orders", "orders" }, Missing)]
    [InlineData(new[] { "Orders" }, Mismatch)]
    [InlineData(new[] { "refunds" }, Mismatch)]
    public async Task The_name_header(string[] names, string message)
    {
        using var rig = new PollRig();

        var reply = await rig.PollAsync(Params(), names: names);

        Assert.Equal(400, reply.Status);
        GoldenJson.AssertByteExact(Failure(-32020, message), reply.Body);
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-111 AC10] with Events off, or with the modern era off, events/poll is "
                          + "an unknown method whatever its header says")]
    [InlineData(false, McpEras.Both)]
    [InlineData(true, McpEras.Legacy)]
    public async Task Off_is_an_unknown_method(bool events, McpEras eras)
    {
        using var rig = new PollRig(options =>
        {
            options.Events = events;
            options.Eras = eras;
        });

        var reply = await rig.PollAsync(Params(), names: []);

        Assert.Equal(404, reply.Status);
        GoldenJson.AssertByteExact(Failure(-32601, "Method not found: events/poll"), reply.Body);
    }
}
