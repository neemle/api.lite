// Provenance: APIL-74 FULL round 1 (reviewer-proposed, placed unchanged).
using Microsoft.Extensions.Primitives;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class SseAcceptParameterAttackTests
{
    [Theory]
    [InlineData("text/event-stream;profile=example;q=0, */*;q=1", true)]
    [InlineData("text/event-stream;profile=example;q=1, */*;q=0", false)]
    public void Nonmatching_media_parameters_do_not_decide(string accept, bool expected)
    {
        Assert.Equal(expected, McpSseAccept.Allows(new StringValues(accept)));
    }
}
