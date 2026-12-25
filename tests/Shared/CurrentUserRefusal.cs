using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

internal static class CurrentUserRefusal
{
    internal const string Text = "the current user's identifier is not a GUID";

    internal const string Body = "{\"error\":\"" + Text + "\"}";

    internal static void IsToolError(string wire)
    {
        using var answer = JsonDocument.Parse(wire);
        var result = answer.RootElement.GetProperty("result");
        Assert.True(result.GetProperty("isError").GetBoolean(), wire);
        Assert.Equal(Text, result.GetProperty("content")[0].GetProperty("text").GetString());
        Assert.Equal("validation", result.GetProperty("structuredContent").GetProperty("kind").GetString());
    }
}
