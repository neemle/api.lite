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

    internal static async Task<IResult> AdmittedAsync(
        McpModernCall call, string name, JsonElement arguments, Func<McpEventType, Task<IResult>> serve)
    {
        var services = call.Http.RequestServices;
        var types = services.GetRequiredService<IMcpEventTypeRegistry>().Snapshot().Types;
        if (!types.TryGetValue(name, out var type))
            return McpEventsPollAnswer.Error(
                call.Id, McpEventsPollAnswer.NotFound, McpEventsPollAnswer.NotFoundText);
        var invocation = new McpToolInvocation(
            type.Name, services, call.Caller, call.Id, arguments, call.Http.RequestAborted);
        if (await McpRegistryGate.RefusedAsync(type.Security!, invocation) is not { } refused)
            return await serve(type);
        return refused.Length == 0
            ? Results.Empty
            : McpEventsPollAnswer.Error(
                call.Id, McpEventsPollAnswer.Forbidden, McpEventsPollAnswer.ForbiddenText);
    }
}
