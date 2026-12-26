namespace Neemle.ApiLite;

internal sealed record McpEventsSubscription(McpModernCall Call, McpEventType Type, McpEventsStreamRequest Request)
{
    internal string Id => Call.Id;

    internal IServiceProvider Services => Call.Http.RequestServices;

    internal McpEventsStreamEnd? Changed(out McpEventType current)
    {
        current = McpEventsAccess.Find(Services, Type.Name)!;
        if (current is null) return McpEventsStreamEnd.Removed;
        if (!string.Equals(current.InputSchema, Type.InputSchema, StringComparison.Ordinal))
            return McpEventsStreamEnd.SchemaChanged("inputSchema");
        if (!string.Equals(current.PayloadSchema, Type.PayloadSchema, StringComparison.Ordinal))
            return McpEventsStreamEnd.SchemaChanged("payloadSchema");
        return current.Delivery.HasFlag(McpEventDelivery.Push) ? null : McpEventsStreamEnd.NoPush;
    }

    internal async Task<McpEventsStreamEnd?> DeniedAsync(CancellationToken token)
    {
        if (Changed(out var current) is { } end) return end;
        return await McpEventsAccess.RefusedAsync(Call, current, Request.Read.Arguments, token) is null
            ? null
            : McpEventsStreamEnd.Revoked;
    }

    internal McpEventRead Read(string? cursor, bool replaying) =>
        (Request.Read with { Cursor = cursor, MaxAgeMs = replaying ? Request.Read.MaxAgeMs : null })
            .Read(Type.Name, Call.Caller);
}
