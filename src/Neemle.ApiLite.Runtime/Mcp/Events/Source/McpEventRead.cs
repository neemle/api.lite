using System.Text.Json;

namespace Neemle.ApiLite;

/// <summary>One read of an event type.</summary>
public sealed record McpEventRead(string Name)
{
    /// <summary>The subscription arguments; absent means the empty object.</summary>
    public JsonElement? Arguments { get; init; }

    /// <summary>The cursor of an earlier answer; null means from now.</summary>
    public string? Cursor { get; init; }

    /// <summary>The most occurrences to answer; null means the source's default.</summary>
    public int? MaxEvents { get; init; }

    /// <summary>The greatest age of an answered occurrence; null means any age.</summary>
    public TimeSpan? MaxAge { get; init; }

    /// <summary>Who reads, for a host source; the in-memory source ignores it.</summary>
    public McpCaller? Caller { get; init; }
}
