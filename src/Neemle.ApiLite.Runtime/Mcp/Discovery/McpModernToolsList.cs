using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

internal static class McpModernToolsList
{
    private static readonly JsonDocumentOptions AnyDepth = new() { MaxDepth = int.MaxValue };

    internal static async Task<IResult> HandleAsync(McpModernCall call)
    {
        var services = call.Http.RequestServices;
        var listed = await services.GetRequiredService<McpBaseCatalogue>().Create(services).AnswerAsync(
            "tools/list", call.Root, call.Id, call.Caller, services, services.GetRequiredService<ApiLiteOptions>());
        using var legacy = JsonDocument.Parse(listed, AnyDepth);
        var tools = legacy.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray()
            .OrderBy(tool => tool.GetProperty("name").GetString(), StringComparer.Ordinal);
        return McpDiscoveryResult.Answer(call, writer =>
        {
            writer.WriteStartArray("tools");
            foreach (var tool in tools) writer.WriteRawValue(tool.GetRawText(), skipInputValidation: true);
            writer.WriteEndArray();
        });
    }
}
