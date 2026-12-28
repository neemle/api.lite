// Provenance: APIL-74 FULL round 3 (reviewer-proposed, placed unchanged).
using Microsoft.Extensions.Primitives;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class SseAcceptQuotedCharsetAttackTests
{
    [Theory]
    [InlineData("text/event-stream;charset=\"utf\\-8\";q=0, */*;q=1", false)]
    [InlineData("text/event-stream;charset=\"utf\\-8\";q=1, */*;q=0", true)]
    public void Quoted_pair_charset_matches_utf8(string accept, bool expected)
    {
        Assert.Equal(expected, McpSseAccept.Allows(new StringValues(accept)));
    }
}
