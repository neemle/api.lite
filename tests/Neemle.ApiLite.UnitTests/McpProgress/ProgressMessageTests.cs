using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ProgressMessageTests
{
    private const string Prefix = "event: message\ndata: ";

    [Theory(DisplayName = "[SEC][UC-043] [APIL-106 AC8] a message that carries captured tool-call markup outside any "
                          + "code span or fence has every such '<' written as &lt;")]
    [InlineData("<function_calls>x</function_calls>", "&lt;function_calls>x&lt;/function_calls>")]
    [InlineData("<invoke name=\"x\">", "&lt;invoke name=\"x\">")]
    [InlineData("<antml:invoke name=\"x\">", "&lt;antml:invoke name=\"x\">")]
    [InlineData("go <function_calls> and `<b>` too", "go &lt;function_calls> and `<b>` too")]
    [InlineData("```\n<function_calls>\n```\nthen <invoke name=\"x\">",
        "```\n<function_calls>\n```\nthen &lt;invoke name=\"x\">")]
    public async Task Captured_markup_is_escaped(string message, string written)
    {
        var rig = new ProgressSinkRig();

        await rig.Sink.ReportAsync(1, null, message);

        Assert.Equal(written, MessageOf(Assert.Single(rig.Frames)));
    }

    [Theory(DisplayName = "[SEC][UC-043] [APIL-106 AC8] a message with no captured markup, or markup only inside a "
                          + "code span or fence, is written as it is")]
    [InlineData("plain <b>bold</b> text")]
    [InlineData("a < b and c > d")]
    [InlineData("`<function_calls>` quoted")]
    [InlineData("```\n<function_calls>\n```")]
    [InlineData("")]
    public async Task Other_messages_are_not_changed(string message)
    {
        var rig = new ProgressSinkRig();

        await rig.Sink.ReportAsync(1, null, message);

        Assert.Equal(message, MessageOf(Assert.Single(rig.Frames)));
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 AC8] a message that is not well-formed UTF-16 is left out and the "
                        + "report still goes")]
    public async Task A_message_that_cannot_be_encoded_is_left_out()
    {
        var rig = new ProgressSinkRig();

        await rig.Sink.ReportAsync(1, null, "ab\ud800");

        Assert.Equal([ProgressSinkRig.Notification("1")], rig.Frames);
    }

    [Theory(DisplayName = "[APIL-106 AC1] total is written when it is zero or more and finite, and left out otherwise")]
    [InlineData(0.0, ",\"total\":0")]
    [InlineData(2.5, ",\"total\":2.5")]
    [InlineData(-1.0, "")]
    [InlineData(double.NaN, "")]
    [InlineData(double.PositiveInfinity, "")]
    public void Total_is_written_only_when_it_is_usable(double total, string written)
    {
        var frame = System.Text.Encoding.UTF8.GetString(McpProgressFrame.Notification("7", 1, total, null).Span);

        Assert.Equal(
            "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/progress\",\"params\":{\"progressToken\":7,"
            + "\"progress\":1" + written + "}}",
            frame);
    }

    [Theory(DisplayName = "[SEC][UC-043] [APIL-106 D5] a message is cut at 4096 UTF-16 characters: one less and "
                          + "exactly the cap are written whole, one more is cut, a surrogate pair is never split")]
    [InlineData(4095, 0, 4095)]
    [InlineData(4096, 0, 4096)]
    [InlineData(4097, 0, 4096)]
    [InlineData(9000, 0, 4096)]
    [InlineData(4094, 1, 4096)]
    [InlineData(4095, 1, 4095)]
    public async Task A_message_is_capped(int letters, int pairs, int written)
    {
        var rig = new ProgressSinkRig();
        var message = new string('a', letters) + string.Concat(Enumerable.Repeat("\ud83d\ude00", pairs));

        await rig.Sink.ReportAsync(1, null, message);

        var sent = MessageOf(Assert.Single(rig.Frames));
        Assert.Equal(written, sent.Length);
        Assert.Equal(message[..written], sent);
    }

    private static string MessageOf(string frame)
    {
        using var document = JsonDocument.Parse(frame[Prefix.Length..].TrimEnd('\n'));
        return document.RootElement.GetProperty("params").GetProperty("message").GetString()!;
    }
}
