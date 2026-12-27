using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

internal static class McpEventsAccess
{
    internal static async Task<IResult> RefusingAsync(McpModernCall call, Func<Task<IResult>> serve)
    {
        try
        {
            return await serve();
        }
        catch (McpEventRefusedException refused)
        {
            return McpEventsPollAnswer.Refused(call.Id, refused);
        }
    }

    internal static async Task<IResult> ReadingAsync(McpModernCall call, Func<Task<IResult>> read)
    {
        try
        {
            return await read();
        }
        catch (Exception error) when (error is not McpEventRefusedException)
        {
            call.Http.RequestAborted.ThrowIfCancellationRequested();
            return McpEventsPollAnswer.Failed(call.Id);
        }
    }

    internal static McpEventType? Find(IServiceProvider services, string name) =>
        services.GetRequiredService<IMcpEventTypeRegistry>().Snapshot().Types.GetValueOrDefault(name);

    internal static Task<string?> RefusedAsync(
        McpModernCall call, McpEventType type, JsonElement arguments, CancellationToken token,
        Func<McpToolInvocation, Task>? unasked = null) =>
        McpRegistryGate.RefusedAsync(type.Security!, new McpToolInvocation(
            type.Name, call.Http.RequestServices, call.Caller, call.Id, arguments, token), unasked);

    internal static async Task<IResult> AdmittedAsync(
        McpModernCall call, string name, JsonElement arguments, Func<McpEventType, Task<IResult>> serve)
    {
        if (Find(call.Http.RequestServices, name) is not { } type)
            return McpEventsPollAnswer.Error(
                call.Id, McpEventsPollAnswer.NotFound, McpEventsPollAnswer.NotFoundText);
        if (await RefusedAsync(call, type, arguments, call.Http.RequestAborted, HandOverAsync) is not { } refused)
            return await serve(type);
        return refused.Length == 0
            ? Results.Empty
            : McpEventsPollAnswer.Error(call.Id, McpEventsPollAnswer.Forbidden, ApiHelpers.ForbiddenText);
    }

    // A refusal of an event type that the library decided, told to the served host, which may record it.
    internal static Task HandOverAsync(McpToolInvocation call) =>
        call.Services.GetRequiredService<McpBaseCatalogue>().Served(call.Services)
            ?.HandRefusalAsync(call, McpHost.RefusedEvent) ?? Task.CompletedTask;
}
