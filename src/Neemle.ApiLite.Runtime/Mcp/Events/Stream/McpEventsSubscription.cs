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
        // A type that has come to need a user refuses a caller with none as the opening would have, and is told so.
        return await McpEventsAccess.RefusedAsync(
            Call, current, Request.Read.Arguments, token, McpEventsAccess.HandOverAsync) is null
            ? null
            : McpEventsStreamEnd.Revoked;
    }

    internal McpEventRead Read(string? cursor, TimeSpan? maxAge) =>
        (Request.Read with { Cursor = cursor }).Read(Type.Name, Call.Caller) with { MaxAge = maxAge };
}
