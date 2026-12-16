using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ProgressPlainTests
{
    private const string Modern =
        """{"jsonrpc":"2.0","id":5,"result":{"resultType":"complete","content":[{"type":"text","text":"done"}]}}""";

    private const string Legacy = """{"jsonrpc":"2.0","id":5,"result":{"content":[{"type":"text","text":"done"}]}}""";

    [Theory(DisplayName = "[SEC][UC-043] [APIL-106 AC2] a modern call with no token, or no event-stream Accept, is one "
                          + "application/json answer, byte for byte what the call gets without a token")]
    [InlineData(null, "text/event-stream")]
    [InlineData("\"tok\"", null)]
    [InlineData("\"tok\"", "application/json")]
    [InlineData("\"tok\"", "text/event-stream;q=0")]
    [InlineData("{}", "text/event-stream")]
    [InlineData("null", "text/event-stream")]
    public async Task Without_a_token_or_the_accept_the_answer_is_json(string? token, string? accept)
    {
        await using var rig = await ProgressRig.StartAsync();
        rig.Add("rt.work", ProgressHandlers.Reports(rig.Time, 1, 2));

        var reply = await rig.SendAsync(ProgressRig.Call("rt.work", token, accept));

        Assert.Equal(200, reply.Status);
        Assert.StartsWith("application/json", reply.ContentType, StringComparison.Ordinal);
        GoldenJson.AssertByteExact(Modern, reply.Body);
        Assert.Equal(0, rig.Budget.Taken);
    }

    [Theory(DisplayName = "[SEC][UC-043] [APIL-106 AC2 S5] on the legacy era a progressToken is accepted and ignored: "
                          + "the answer is the legacy JSON, with no resultType")]
    [InlineData("\"tok\"", "text/event-stream")]
    [InlineData("7", "*/*")]
    public async Task On_the_legacy_era_the_token_is_ignored(string token, string accept)
    {
        await using var rig = await ProgressRig.StartAsync();
        rig.Add("rt.work", ProgressHandlers.Reports(rig.Time, 1, 2));

        var reply = await rig.SendAsync(ProgressRig.LegacyCall("rt.work", token, accept));

        Assert.Equal(200, reply.Status);
        Assert.StartsWith("application/json", reply.ContentType, StringComparison.Ordinal);
        GoldenJson.AssertByteExact(Legacy, reply.Body);
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 AC2 S2] a tool that reports nothing stays one JSON answer even with "
                        + "a token and an event-stream Accept, and its slot is returned")]
    public async Task A_tool_that_reports_nothing_is_json()
    {
        await using var rig = await ProgressRig.StartAsync();
        rig.Add("rt.silent", ProgressHandlers.Silent());

        var reply = await rig.SendAsync(ProgressRig.Call("rt.silent"));
        await rig.EndedAsync();

        Assert.Equal(200, reply.Status);
        Assert.StartsWith("application/json", reply.ContentType, StringComparison.Ordinal);
        GoldenJson.AssertByteExact(Modern, reply.Body);
        Assert.Equal(0, rig.Budget.Taken);
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 AC2] a handler that fails before it reported answers the ordinary "
                        + "JSON tool error, and a generated tool is the same bytes with or without a token")]
    public async Task A_failure_before_progress_and_a_generated_tool_stay_json()
    {
        await using var rig = await ProgressRig.StartAsync();
        rig.Add("rt.fails", _ => throw new InvalidOperationException("secret detail"));

        var failed = await rig.SendAsync(ProgressRig.Call("rt.fails"));
        var withToken = await rig.SendAsync(ProgressRig.Call(LegacyPinHost.Mid));
        var without = await rig.SendAsync(ProgressRig.Call(LegacyPinHost.Mid, null, null));

        Assert.StartsWith("application/json", failed.ContentType, StringComparison.Ordinal);
        Assert.Contains("Tool execution failed", failed.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("secret detail", failed.Body, StringComparison.Ordinal);
        Assert.Equal(without.Body, withToken.Body);
        Assert.Equal(without.ContentType, withToken.ContentType);
    }
}
