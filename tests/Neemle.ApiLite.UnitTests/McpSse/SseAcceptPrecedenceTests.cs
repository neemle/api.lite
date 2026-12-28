using Microsoft.Extensions.Primitives;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-74, OQ-019.17: of text/event-stream, text/* and */*, the most specific range the header names decides, as
// RFC 9110 section 12.5.1 has it. A less specific range does not give back what a more specific one refuses.
[Trait("Layer", "Unit")]
public sealed class SseAcceptPrecedenceTests
{
    [Theory(DisplayName = "[SEC][UC-041] [APIL-74] a stream is not acceptable when the most specific range present "
                          + "refuses it, whatever a less specific one allows")]
    [InlineData("text/event-stream;q=0, */*;q=1")]
    [InlineData("text/event-stream;q=0, */*")]
    [InlineData("*/*, text/event-stream;q=0")]
    [InlineData("text/*;q=0, */*")]
    [InlineData("text/event-stream;q=0, text/*")]
    [InlineData("text/event-stream;q=abc, */*")]
    [InlineData("TEXT/Event-Stream;q=0, */*")]
    [InlineData("*/*", "text/event-stream;q=0")]
    public void The_most_specific_range_refuses(params string[] accept)
    {
        Assert.False(McpSseAccept.Allows(new StringValues(accept)));
    }

    [Theory(DisplayName = "[SEC][UC-041] [APIL-74] a stream is acceptable when a range of the most specific level "
                          + "present allows it, whatever a less specific one refuses")]
    [InlineData("text/event-stream, */*;q=0")]
    [InlineData("text/event-stream, text/*;q=0")]
    [InlineData("text/*, */*;q=0")]
    [InlineData("text/event-stream;q=0.1, */*;q=0")]
    [InlineData("text/event-stream;q=0, text/event-stream;q=0.5")]
    [InlineData("text/event-stream;charset=\"UTF-8\", */*;q=0")]
    [InlineData("text/event-stream;charset=utf-8, text/event-stream;q=0")]
    public void The_most_specific_range_allows(params string[] accept)
    {
        Assert.True(McpSseAccept.Allows(new StringValues(accept)));
    }
}
