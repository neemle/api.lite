using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class LongDeclaredMemberTests
{
    [Fact(DisplayName = "[SEC] a long declared record member remains readable")]
    public void A_declared_name_is_compared_without_truncation()
    {
        var name = new string('a', 81);
        using var document = JsonDocument.Parse("{\"" + name + "\":1}");

        var accepted = McpArgs.TryDeclaredMembers(
            document.RootElement, "value[0]", [name], out var error);

        Assert.True(accepted, error);
        Assert.Equal("", error);
    }
}
