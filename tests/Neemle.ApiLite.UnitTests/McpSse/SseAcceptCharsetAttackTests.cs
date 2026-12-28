// Provenance: APIL-74 FULL round 2 (reviewer-proposed, placed unchanged).
using Microsoft.Extensions.Primitives;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class SseAcceptCharsetAttackTests
{
    [Theory]
    [InlineData("text/event-stream;charset=iso-8859-1;q=1, */*;q=0", false)]
    [InlineData("text/event-stream;charset=iso-8859-1;q=0, */*;q=1", true)]
    public void Unsupported_charset_does_not_decide(string accept, bool expected)
    {
        Assert.Equal(expected, McpSseAccept.Allows(new StringValues(accept)));
    }
}
