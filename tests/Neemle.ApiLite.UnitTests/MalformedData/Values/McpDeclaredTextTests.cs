using System.Text;
using System.Text.Json;
using Xunit;
using static Neemle.ApiLite.Tests.McpDocuments;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class McpDeclaredTextTests
{
    private const string Call =
        """{"jsonrpc":"2.0","id":"é","method":"tools/call","params":{"name":"count.it","arguments":{}}}""";

    [Theory(DisplayName = "[SEC][APIL-208 AC15] the MCP endpoint reads its body in the declared charset on both eras")]
    [InlineData("iso-8859-1", false)]
    [InlineData("\"utf-16\"", false)]
    [InlineData("iso-8859-1", true)]
    public async Task A_declared_charset_is_honoured(string charset, bool modern)
    {
        var host = new ToolsCallRoutineTests.CountingHost();
        await using var rig = await StartAsync(host);

        // A modern request states its protocol version and capabilities under params._meta, or it is refused unread.
        var call = modern ? ModernMeta.Complete(Call) : Call;

        var reply = await rig.SendAsync(Request(Encoding.GetEncoding(charset.Trim('"')).GetBytes(call), charset, modern));

        using var answer = JsonDocument.Parse(reply.Body);
        Assert.Equal("é", answer.RootElement.GetProperty("id").GetString());
        Assert.Single(host.Dispatched);
    }

    [Theory(DisplayName = "[SEC][APIL-208 AC15] a charset the MCP endpoint cannot read, or bytes outside it, are a "
                          + "parse error and no tool runs")]
    [InlineData("bogus", false)]
    [InlineData("us-ascii", false)]
    [InlineData("bogus", true)]
    public async Task An_unreadable_charset_is_a_parse_error(string charset, bool modern)
    {
        var host = new ToolsCallRoutineTests.CountingHost();
        await using var rig = await StartAsync(host);

        var reply = await rig.SendAsync(Request(Encoding.UTF8.GetBytes(Call), charset, modern));

        Assert.Contains("-32700", reply.Body, StringComparison.Ordinal);
        Assert.Empty(host.Dispatched);
    }

    [Theory(DisplayName = "[SEC][APIL-208 AC15] a JSON argument with a repeated member or a number beyond range is "
                          + "refused, as REST refuses the same body")]
    [InlineData("""{"a":1,"a":2}""", "A member of 'a' appears more than once.")]
    [InlineData("""[{"b":{"c":1,"c":1}}]""", "A member of 'a' appears more than once.")]
    [InlineData("""{"b":1e999}""", "a must be a JSON value nested at most 64 levels; got an object.")]
    public void A_faulty_json_argument_is_refused(string value, string start)
    {
        Assert.False(McpArgs.TryReadable(Of(value), "a", "json", out var error));
        Assert.StartsWith(start, error, StringComparison.Ordinal);
        Assert.Null(McpArgs.ValueN(Of(value), "a"));
    }

    private static HttpRequestMessage Request(byte[] body, string charset, bool modern)
    {
        var request = modern ? ToolsCallRig.ModernRequest("", "count.it") : ToolsCallRig.Legacy("");
        request.Content = new ByteArrayContent(body);
        request.Content.Headers.TryAddWithoutValidation("Content-Type", "application/json; charset=" + charset);
        return request;
    }

    private static Task<ToolsCallRig> StartAsync(McpHost host) =>
        ToolsCallRig.StartAsync(new("apil208.charset", nameof(ToolsCallRoutineTests.CountingHost), _ => host));
}
