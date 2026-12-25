using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

internal sealed record McpEventsSubscription(
    string Id, McpCaller Caller, IServiceProvider Services, McpEventType Type, McpEventsStreamRequest Request)
{
    internal Task<string?> RefusedAsync(McpToolSecurity security, CancellationToken token) =>
        McpRegistryGate.RefusedAsync(
            security, new McpToolInvocation(Type.Name, Services, Caller, Id, Request.Arguments, token));

    internal McpEventsStreamEnd? Changed(out McpEventType current)
    {
        var types = Services.GetRequiredService<IMcpEventTypeRegistry>().Snapshot().Types;
        if (!types.TryGetValue(Type.Name, out current!)) return McpEventsStreamEnd.Removed;
        if (!string.Equals(current.InputSchema, Type.InputSchema, StringComparison.Ordinal))
            return McpEventsStreamEnd.SchemaChanged("inputSchema");
        if (!string.Equals(current.PayloadSchema, Type.PayloadSchema, StringComparison.Ordinal))
            return McpEventsStreamEnd.SchemaChanged("payloadSchema");
        return current.Delivery.HasFlag(McpEventDelivery.Push) ? null : McpEventsStreamEnd.NoPush;
    }

    internal async Task<McpEventsStreamEnd?> DeniedAsync(CancellationToken token)
    {
        if (Changed(out var current) is { } end) return end;
        return await RefusedAsync(current.Security!, token) is null ? null : McpEventsStreamEnd.Revoked;
    }

    internal McpEventRead Read(string? cursor, bool replaying) => new(Type.Name)
    {
        Arguments = Request.Arguments,
        Cursor = cursor,
        MaxAge = replaying && Request.MaxAgeMs is { } age ? TimeSpan.FromMilliseconds(age) : null,
        Caller = Caller,
    };
}
