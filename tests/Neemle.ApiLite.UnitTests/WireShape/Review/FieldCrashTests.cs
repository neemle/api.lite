// APIL-222, FULL pass, round 1.
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class FieldCrashTests
{
    [Fact]
    public void Included_field_can_be_described()
    {
        var compilation = WireShapeFixture.Compile(
            """
            public sealed class Request
            {
                [JsonInclude] public int Count;
            }
            """,
            """
            [Post("take")] public Task<IResult> Take(Request request) => null!;
            """);

        var shape = WireShapeFixture.Read(compilation, "Take", ("ApiLiteJson", "stj"));

        Assert.Equal(["Request: count=int"], WireShapeFixture.Spelt(shape.Requests));
        Assert.Empty(shape.Reasons);
    }
}
