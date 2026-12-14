using Microsoft.AspNetCore.Http;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class McpListenRequestIdTests
{
    private const string Honoured = """{"toolsListChanged":true}""";

    private const string Refusal =
        """{"jsonrpc":"2.0","id":null,"error":{"code":-32600,"message":"Invalid Request"}}""";

    public static TheoryData<string> Accepted => new() { "-1", "1.5", "\"sub-1\"", Text(256), Number(256) };

    public static TheoryData<string> Refused => new() { Text(257), Number(257), "null", "true", "{}", "[]" };

    [Theory(DisplayName = "[SEC][UC-044] [APIL-96] a string or number id of at most 256 raw characters opens the "
                          + "stream and is acknowledged verbatim")]
    [MemberData(nameof(Accepted))]
    public async Task A_short_string_or_number_id_is_acknowledged(string id)
    {
        var rig = new McpListenRig();

        var call = await rig.StartAsync(id: id);

        Assert.Equal(McpListenRig.Acknowledged(id, Honoured), await call.Sink.NextAsync());
        Assert.Equal(StatusCodes.Status200OK, call.Context.Response.StatusCode);
        await call.CloseAsync();
    }

    [Theory(DisplayName = "[SEC][UC-044] [APIL-96] any other id is refused 400 without being echoed, with no slot "
                          + "taken and nothing registered")]
    [MemberData(nameof(Refused))]
    public async Task Any_other_id_is_refused(string id)
    {
        var rig = new McpListenRig();
        var added = rig.Registry.NextAdded;

        var call = await rig.StartAsync(id: id);
        var body = await call.Sink.NextAsync();

        Assert.Equal(StatusCodes.Status400BadRequest, call.Context.Response.StatusCode);
        GoldenJson.AssertByteExact(Refusal, body);
        await call.EndedAsync();
        Assert.Equal(0, rig.Budget.Taken);
        Assert.False(added.IsCompleted);
        Assert.Empty(rig.Registry.Open);
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-96] the id is checked before a slot is asked for, so a long id is 400 "
                        + "and not 503 when every slot is held")]
    public async Task A_long_id_is_refused_before_the_slot()
    {
        var rig = new McpListenRig(options => options.MaxStreams = 1);
        var held = await rig.OpenAsync();

        var call = await rig.StartAsync(id: Text(257));
        var body = await call.Sink.NextAsync();

        Assert.Equal(StatusCodes.Status400BadRequest, call.Context.Response.StatusCode);
        GoldenJson.AssertByteExact(Refusal, body);
        Assert.Equal(1, rig.Budget.Taken);
        await held.CloseAsync();
    }

    [Fact(DisplayName = "[SEC][UC-044] [APIL-96] over the real Kestrel host an id of 257 raw characters is 400 and "
                        + "nothing is registered")]
    public async Task A_long_id_is_refused_over_http()
    {
        await using var rig = await McpListenHttpRig.StartAsync();
        var added = rig.Registry.NextAdded;

        using var response = await rig.SendAsync(McpListenHttpRig.Request(Text(257)));

        Assert.Equal(StatusCodes.Status400BadRequest, (int)response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType!.MediaType);
        GoldenJson.AssertByteExact(Refusal, await response.Content.ReadAsByteArrayAsync());
        Assert.False(added.IsCompleted);
        Assert.Empty(rig.Registry.Open);
        Assert.Equal(0, rig.Budget.Taken);
    }

    private static string Text(int rawLength) => "\"" + new string('a', rawLength - 2) + "\"";

    private static string Number(int digits) => new('1', digits);
}
