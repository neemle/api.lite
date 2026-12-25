namespace Neemle.ApiLite;

internal sealed record McpEventsSubscription(McpModernCall Call, McpEventType Type, McpEventsStreamRequest Request)
{
    internal string Id => Call.Id;

    internal IServiceProvider Services => Call.Http.RequestServices;

    internal McpEventsStreamEnd? Changed(out McpEventType current)
    {
        current = McpEventsAccess.Find(Services, Type.Name)!;
        return McpEventsStreamEnd.Changed(
            current, Type.InputSchema, Type.PayloadSchema, McpEventDelivery.Push, McpEventsStreamEnd.NoPush);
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
