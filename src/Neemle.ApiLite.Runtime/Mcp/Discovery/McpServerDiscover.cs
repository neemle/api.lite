using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

internal static class McpServerDiscover
{
    internal static async Task<IResult> HandleAsync(McpModernCall call)
    {
        var services = call.Http.RequestServices;
        var options = services.GetRequiredService<ApiLiteOptions>();
        var host = services.GetRequiredService<McpBaseCatalogue>().Create(services);
        var tools = McpDiscoveryResult.HasRegistry(services) || host.BaseTools.Count > 0;
        var outcome = options.Mcp.Eras == McpEras.Legacy
            ? Task.FromResult(false)
            : await McpDiscoveryResult.ListChangedAsync(services);
        bool? listChanged = outcome.IsCompleted ? await outcome : null;
        var events = McpEventsGate.Offered(services, options);
        return McpDiscoveryResult.Answer(call, McpCacheScope.Of(host, services), writer =>
        {
            WriteVersions(writer, options.Mcp.Eras);
            WriteCapabilities(writer, tools, listChanged is true, events);
            if (options.McpInstructions is { } instructions) writer.WriteString("instructions", instructions);
        }, listChanged is not null);
    }

    private static void WriteVersions(Utf8JsonWriter writer, McpEras eras)
    {
        writer.WriteStartArray("supportedVersions");
        foreach (var version in McpEraDecision.Supported(eras)) writer.WriteStringValue(version);
        writer.WriteEndArray();
    }

    private static void WriteCapabilities(Utf8JsonWriter writer, bool tools, bool listChanged, bool events)
    {
        writer.WriteStartObject("capabilities");
        if (tools)
        {
            writer.WriteStartObject("tools");
            if (listChanged) writer.WriteBoolean("listChanged", true);
            writer.WriteEndObject();
        }

        if (events)
        {
            writer.WriteStartObject("extensions");
            writer.WriteStartObject(McpEventsExtension.Id);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        writer.WriteEndObject();
    }
}
