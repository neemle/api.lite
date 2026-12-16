using System.Text.Json;

namespace Neemle.ApiLite.Tests;

internal readonly record struct RuntimeReply(int Status, string Body)
{
    internal string[] Names()
    {
        using var document = JsonDocument.Parse(Body);
        return
        [
            .. document.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray()
                .Select(tool => tool.GetProperty("name").GetString()!),
        ];
    }

    internal string Scope()
    {
        using var document = JsonDocument.Parse(Body);
        return document.RootElement.GetProperty("result").GetProperty("cacheScope").GetString()!;
    }

    internal bool IsToolError()
    {
        using var document = JsonDocument.Parse(Body);
        return document.RootElement.TryGetProperty("result", out var result)
            && result.TryGetProperty("isError", out var flag) && flag.GetBoolean();
    }

    internal string Text()
    {
        using var document = JsonDocument.Parse(Body);
        var root = document.RootElement;
        return root.TryGetProperty("error", out var error)
            ? error.GetProperty("message").GetString()!
            : root.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!;
    }

    internal int? ErrorCode()
    {
        using var document = JsonDocument.Parse(Body);
        return document.RootElement.TryGetProperty("error", out var error)
            ? error.GetProperty("code").GetInt32()
            : null;
    }
}
