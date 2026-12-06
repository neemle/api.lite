using System.Text.Json;

namespace Neemle.ApiLite;

// One JSON-RPC request as the host's dispatch sees it: the method, the id spelt as it arrived, and for tools/call the tool
// name and its arguments. The request document stays inside the library.
public sealed class McpRequest
{
    internal McpRequest(string? method, string id, JsonElement root)
    {
        Method = method;
        Id = id;
        Root = root;
    }

    public string? Method { get; }

    public string Id { get; }

    internal JsonElement Root { get; }

    // The tool call this request carries: params is an object with a string name. arguments is whatever params.arguments
    // holds, and an absent member is the same as no arguments at all.
    public bool TryReadToolCall(out McpToolCall call)
    {
        call = default;
        if (!Root.TryGetProperty("params", out var p) || p.ValueKind != JsonValueKind.Object
            || !p.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String)
            return false;
        call = new McpToolCall(
            name.GetString()!, new McpArguments(p.TryGetProperty("arguments", out var a) ? a : default));
        return true;
    }
}

public readonly record struct McpToolCall(string Name, McpArguments Arguments);
