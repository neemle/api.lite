using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

internal static class McpServerDiscover
{
    internal static Task<IResult> HandleAsync(McpModernCall call)
    {
        var services = call.Http.RequestServices;
        var options = services.GetRequiredService<ApiLiteOptions>();
        var tools = McpDiscoveryResult.HasRegistry(services)
            || services.GetRequiredService<McpBaseCatalogue>().Create(services).BaseTools.Count > 0;
        return Task.FromResult(McpDiscoveryResult.Answer(call, writer =>
        {
            WriteVersions(writer, options.Mcp.Eras);
            WriteCapabilities(writer, tools, ListChanged(services, options.Mcp));
            if (options.McpInstructions is { } instructions) writer.WriteString("instructions", instructions);
        }));
    }

    private static bool ListChanged(IServiceProvider services, McpOptions options) =>
        options.Eras != McpEras.Legacy
        && McpDiscoveryResult.HasRegistry(services)
        && services.GetService<IMcpChangeSignal>() is not null;

    private static void WriteVersions(Utf8JsonWriter writer, McpEras eras)
    {
        writer.WriteStartArray("supportedVersions");
        foreach (var version in McpEraDecision.Supported(eras)) writer.WriteStringValue(version);
        writer.WriteEndArray();
    }

    private static void WriteCapabilities(Utf8JsonWriter writer, bool tools, bool listChanged)
    {
        writer.WriteStartObject("capabilities");
        if (tools)
        {
            writer.WriteStartObject("tools");
            if (listChanged) writer.WriteBoolean("listChanged", true);
            writer.WriteEndObject();
        }

        writer.WriteEndObject();
    }
}
