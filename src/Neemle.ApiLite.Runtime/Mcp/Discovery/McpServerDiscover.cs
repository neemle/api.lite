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
        var registry = McpDiscoveryResult.HasRegistry(services);
        var tools = registry || host.BaseTools.Count > 0;
        var outcome = options.Mcp.Eras == McpEras.Legacy
            ? Task.FromResult(false)
            : await McpDiscoveryResult.SignalledAsync(services);
        bool? signalled = outcome.IsCompleted ? await outcome : null;
        var events = McpEventsGate.Offered(services, options);
        // While the signal is being asked, an answer that could declare a list change is not to be cached.
        var pending = signalled is null && (registry || events);
        return McpDiscoveryResult.Answer(call, McpCacheScope.Of(host, services), writer =>
        {
            WriteVersions(writer, options.Mcp.Eras);
            // MUTANT AC7: the events capability is always {}.
            WriteCapabilities(writer, tools, registry && signalled is true, events, false);
            if (options.McpInstructions is { } instructions) writer.WriteString("instructions", instructions);
        }, !pending);
    }

    private static void WriteVersions(Utf8JsonWriter writer, McpEras eras)
    {
        writer.WriteStartArray("supportedVersions");
        foreach (var version in McpEraDecision.Supported(eras)) writer.WriteStringValue(version);
        writer.WriteEndArray();
    }

    private static void WriteCapabilities(
        Utf8JsonWriter writer, bool tools, bool listChanged, bool events, bool eventsListChanged)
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
            if (eventsListChanged) writer.WriteBoolean("listChanged", true);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        writer.WriteEndObject();
    }
}
