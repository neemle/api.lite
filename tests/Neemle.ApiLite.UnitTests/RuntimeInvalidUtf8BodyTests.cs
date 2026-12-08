using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-178 (Runtime, unit stage): a body that is not UTF-8 is refused as a body that is not JSON is, before any codec
// reads it.
[Trait("Layer", "Unit")]
public sealed class RuntimeInvalidUtf8BodyTests
{
    [Fact(DisplayName = "a body whose bytes are not UTF-8 is a JsonException that says so, and no codec is asked")]
    public async Task A_body_that_is_not_utf8_is_refused()
    {
        var context = new DefaultHttpContext();
        context.Request.Body = new MemoryStream([0x7B, 0xFF, 0xFE, 0x7D]);

        var refused = await Assert.ThrowsAsync<JsonException>(
            () => JsonLiteHttp.ReadBodyAsync<string>(context.Request));

        Assert.Equal("The request body is not valid UTF-8.", refused.Message);
    }
}
