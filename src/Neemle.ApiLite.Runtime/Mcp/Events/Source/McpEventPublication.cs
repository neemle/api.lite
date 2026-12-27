using System.Text.Json;

namespace Neemle.ApiLite;

/// <summary>One occurrence to publish: the event type and its payload.</summary>
public sealed record McpEventPublication(string Name, JsonElement Data)
{
    /// <summary>The subscription arguments the occurrence belongs to; absent means the empty object.</summary>
    public JsonElement? Arguments { get; init; }

    /// <summary>The identifier of the upstream event; absent means the source makes one.</summary>
    public string? EventId { get; init; }
}
