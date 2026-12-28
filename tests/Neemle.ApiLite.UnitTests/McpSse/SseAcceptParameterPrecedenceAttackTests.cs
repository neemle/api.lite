// Provenance: APIL-74 FULL round 3 (reviewer-proposed, placed unchanged).
using Microsoft.Extensions.Primitives;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class SseAcceptParameterPrecedenceAttackTests
{
    [Fact]
    public void Matching_parameterized_range_takes_precedence()
    {
        Assert.False(McpSseAccept.Allows(new StringValues(
            "text/event-stream;charset=utf-8;q=0, text/event-stream;q=1")));
    }
}
