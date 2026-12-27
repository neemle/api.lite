using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class StringListPreservationTests
{
    [Fact]
    public void String_list_preserves_supplied_text()
    {
        using var document = JsonDocument.Parse(
            """{"tags":[" Example text "]}""");

        Assert.True(
            McpArgs.TryStrList(
                document.RootElement,
                "tags",
                out var values,
                out var error),
            error);

        Assert.NotNull(values);

        Assert.Equal(
            " Example text ",
            Assert.Single(values));
    }
}
