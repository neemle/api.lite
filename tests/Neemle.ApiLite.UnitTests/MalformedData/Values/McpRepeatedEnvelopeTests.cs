using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class McpRepeatedEnvelopeTests
{
    private const string Unreadable = """{"count":"abc"}""";

    public static TheoryData<string, string, bool> Repeated()
    {
        var rows = new TheoryData<string, string, bool>();
        foreach (var modern in new[] { false, true })
        {
            rows.Add(
                "arguments",
                Body($$$"""{"name":"count.it","arguments":{{{Unreadable}}},"arguments":{}}"""),
                modern);
            rows.Add("name", Body("""{"name":"other","name":"count.it","arguments":{}}"""), modern);
            rows.Add(
                "params",
                Body($$$"""{"name":"count.it","arguments":{{{Unreadable}}}},"params":{"name":"count.it"}"""),
                modern);
        }

        return rows;
    }

    [Theory(DisplayName = "[SEC][APIL-207 AC13] a tools/call that repeats params, name or arguments is refused on "
                          + "both eras and no tool runs")]
    [MemberData(nameof(Repeated))]
    public async Task A_repeated_envelope_member_is_refused(string member, string body, bool modern)
    {
        var host = new ToolsCallRoutineTests.CountingHost();
        await using var rig = await StartAsync(host);

        var reply = await rig.SendAsync(Request(body, modern));

        Assert.Equal(200, reply.Status);
        using var answer = JsonDocument.Parse(reply.Body);
        var result = answer.RootElement.GetProperty("result");
        var error = result.GetProperty("structuredContent");
        Assert.True(result.GetProperty("isError").GetBoolean());
        Assert.Equal("validation", error.GetProperty("kind").GetString());
        Assert.StartsWith(
            $"'{member}' appears more than once.", error.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Equal(modern, result.TryGetProperty("resultType", out _));
        Assert.Empty(host.Dispatched);
    }

    [Theory(DisplayName = "[SEC][APIL-207 AC13] a tools/call notification that repeats arguments runs no tool")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_notification_with_a_repeated_member_runs_nothing(bool modern)
    {
        var host = new ToolsCallRoutineTests.CountingHost();
        await using var rig = await StartAsync(host);

        var reply = await rig.SendAsync(Request(
            """{"jsonrpc":"2.0","method":"tools/call","params":{"name":"count.it","arguments":{},"arguments":{}}}""",
            modern));

        Assert.Equal((202, ""), (reply.Status, reply.Body));
        Assert.Empty(host.Dispatched);
    }

    private static string Body(string parameters) =>
        $$$"""{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{{{parameters}}}}""";

    private static HttpRequestMessage Request(string body, bool modern) =>
        modern ? ToolsCallRig.ModernRequest(body, "count.it") : ToolsCallRig.Legacy(body);

    private static Task<ToolsCallRig> StartAsync(McpHost host) =>
        ToolsCallRig.StartAsync(new("apil207.repeated", nameof(ToolsCallRoutineTests.CountingHost), _ => host));
}
