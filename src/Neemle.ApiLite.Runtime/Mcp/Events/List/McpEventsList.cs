using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

internal static class McpEventsList
{
    internal const string Method = "events/list";

    internal static async Task<IResult> HandleAsync(McpModernCall call)
    {
        if (!McpRequestParams.Allows(call.Root, "params", out var parameters, JsonValueKind.Object)
            || !McpRequestParams.Allows(parameters, "cursor", out _, JsonValueKind.String))
            return McpRequestParams.Invalid(call.Id, "'params' is an object and 'cursor' is a string");
        var registry = call.Http.RequestServices.GetRequiredService<IMcpEventTypeRegistry>();
        var listed = await McpEventVisibility.ListedAsync(registry.Snapshot(), call);
        return McpEraResult.Json(StatusCodes.Status200OK, McpWire.Envelope(call.Id, McpEventsJson.Render(listed)));
    }
}
