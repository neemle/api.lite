using System.Text;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class HeaderLookupTests
{
    private static async Task<string?> Mismatch(string body)
    {
        var context = new DefaultHttpContext();
        context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        context.Request.Headers["Mcp-Method"] = "tools/call";
        context.Request.Headers["Mcp-Name"] = "a.tool";
        using var peek = await McpEraPeek.ReadAsync(context);
        return McpRequestHeaderChecks.FirstMismatch(context.Request.Headers, peek);
    }

    [Theory(DisplayName = "[SEC][APIL-208 AC15] a member name or a header-bearing text that cannot be read is a "
                          + "mismatch, never a throw")]
    [InlineData("""{"m\ud800zzzzzzzzzz":1}""", "Mcp-Method")]
    [InlineData("""{"method":"tools/call","p\ud800zzzzzzzzzz":1}""", "Mcp-Name")]
    [InlineData("""{"method":"tools/call","params":{"n\ud800zzzzzzzzzz":1}}""", "Mcp-Name")]
    [InlineData("""{"method":"tools/call","params":{"name":"\ud800"}}""", "Mcp-Name")]
    [InlineData("""{"method":"tools/call","params":{"name":"other"}}""", "Mcp-Name")]
    [InlineData("""{"method":"ping"}""", "Mcp-Method")]
    public async Task An_unreadable_lookup_is_a_mismatch(string body, string header) =>
        Assert.Equal(header, await Mismatch(body));

    [Theory(DisplayName = "[APIL-208 AC15] a body with nothing to compare, or an equal value, is no mismatch")]
    [InlineData("""{"method":"tools/call","params":{"name":"a.tool"}}""")]
    [InlineData("""{"method":"tools/call","params":7}""")]
    [InlineData("""{"method":7,"params":{}}""")]
    public async Task An_agreeing_body_is_no_mismatch(string body) => Assert.Null(await Mismatch(body));
}
