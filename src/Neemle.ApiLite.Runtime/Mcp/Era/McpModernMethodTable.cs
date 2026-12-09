using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

internal delegate Task<IResult> McpModernHandler(McpModernCall call);

internal sealed class McpModernMethodTable(IReadOnlyDictionary<string, McpModernHandler> handlers)
{
    internal bool TryGet(string? method, out McpModernHandler handler)
    {
        handler = null!;
        return method is not null && handlers.TryGetValue(method, out handler!);
    }
}
