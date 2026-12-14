// Adversarial review provenance: (APIL-91, FULL, round 1).
using Microsoft.Extensions.Primitives;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class SseAcceptMalformedRangeTests
{
    [Theory]
    [InlineData("text/event-stream, application/json;q=")]
    [InlineData("application/json;q=, text/event-stream")]
    public void A_malformed_range_does_not_discard_an_acceptable_range(string accept)
    {
        Assert.True(McpSseAccept.Allows(new StringValues(accept)));
    }

    [Fact]
    public void A_malformed_repeated_header_does_not_discard_an_acceptable_header()
    {
        Assert.True(McpSseAccept.Allows(
            new StringValues(new[] { "application/json;q=", "text/event-stream" })));
    }
}
