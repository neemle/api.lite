using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

internal static class McpDiscoveryResult
{
    private const string ServerInfoKey = "io.modelcontextprotocol/serverInfo";

    private const string CacheScope = "public";

    internal static bool HasRegistry(IServiceProvider services) => services.GetService<IMcpToolRegistry>() is not null;

    internal static bool SendsListChanged(IServiceProvider services) =>
        services.GetService<IMcpChangeSignal>() is not null
        && services.GetRequiredService<McpListenRegistry>().Subscribe()
        && HasRegistry(services);

    internal static IResult Answer(McpModernCall call, Action<Utf8JsonWriter> members)
    {
        var services = call.Http.RequestServices;
        var options = services.GetRequiredService<ApiLiteOptions>();
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString(McpModernToolsCall.ResultType, McpModernToolsCall.Complete);
            members(writer);
            writer.WriteNumber("ttlMs", TtlMs(services, options.Mcp));
            writer.WriteString("cacheScope", CacheScope);
            WriteServerInfo(writer, options);
            writer.WriteEndObject();
        }

        var result = Encoding.UTF8.GetString(stream.ToArray());
        return McpEraResult.Json(StatusCodes.Status200OK, McpWire.Envelope(call.Id, result));
    }

    private static long TtlMs(IServiceProvider services, McpOptions options) =>
        HasRegistry(services) && services.GetService<IMcpChangeSignal>() is null
            ? 0
            : (long)options.CacheTtl.TotalMilliseconds;

    private static void WriteServerInfo(Utf8JsonWriter writer, ApiLiteOptions options)
    {
        writer.WriteStartObject("_meta");
        writer.WriteStartObject(ServerInfoKey);
        writer.WriteString("name", options.McpServerName);
        writer.WriteString("version", options.Version);
        writer.WriteEndObject();
        writer.WriteEndObject();
    }
}
