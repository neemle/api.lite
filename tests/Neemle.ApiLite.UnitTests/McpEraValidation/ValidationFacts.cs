using System.Text;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite.Tests;

// The names, bodies and golden answers the APIL-86 rows share.
internal static class ValidationFacts
{
    internal const string VersionHeader = "MCP-Protocol-Version";
    internal const string Modern = "2026-07-28";
    internal const string MethodHeader = "Mcp-Method";
    internal const string NameHeader = "Mcp-Name";
    internal const string ToolsList = WireText.ToolsList;
    internal const string ToolsCall = """{"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"name":"echo"}}""";
    internal const string Forbidden = "403 {\"error\":\"Forbidden\"}";
    internal const string ServedList = "modern:tools/list:7:caller-1";

    internal static (string, string[]) Header(string name, params string[] values) => (name, values);

    internal static (string, string[]) ModernHeader => Header(VersionHeader, Modern);

    internal static string MetaBody(string method, string meta, string? name = null) =>
        "{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"" + method + "\",\"params\":{"
        + (name is null ? "" : "\"name\":\"" + name + "\",")
        + "\"_meta\":{\"io.modelcontextprotocol/protocolVersion\":\"" + meta + "\"}}}";

    internal static string Missing(string header, string id = "null") =>
        "400 {\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"error\":{\"code\":-32020,\"message\":\"Missing or invalid header: "
        + header + "\"}}";

    internal static string Mismatch(string header, string id = "7") =>
        "400 {\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"error\":{\"code\":-32020,\"message\":\"Header does not match the request body: "
        + header + "\"}}";

    internal static string Unsupported(string requested, string id = "null") =>
        "400 {\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"error\":{\"code\":-32022,\"message\":\"Unsupported protocol version\","
        + "\"data\":{\"supported\":[\"2026-07-28\",\"2025-06-18\"],\"requested\":\"" + requested + "\"}}}";

    internal static string Describe(EraAnswer answer) => answer.Status + " " + answer.Body;

    // The longest run of one character that an answer repeats: a refusal never echoes more than 64 of a value.
    internal static int LongestRun(string text, char c)
    {
        int best = 0, run = 0;
        foreach (var each in text)
        {
            run = each == c ? run + 1 : 0;
            best = Math.Max(best, run);
        }

        return best;
    }

    internal static async Task<WireReply> PostAsync(
        HttpClient client, string body, params (string Name, string Value)[] headers)
    {
        if (headers.Any(header => ModernMeta.SaysModern(header.Name, header.Value))) body = ModernMeta.Complete(body);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        foreach (var (name, value) in headers)
            if (name == "Host") request.Headers.Host = value;
            else request.Headers.TryAddWithoutValidation(name, value);
        using var response = await client.SendAsync(request);
        return await WireReply.ReadAsync(response);
    }

    internal static Task<LoopbackMcpHost> StartAsync(McpEras eras, EraRig rig, Action<ApiLiteOptions>? configure = null)
    {
        var options = new ApiLiteOptions();
        LegacyPinHost.Configure(options);
        options.Mcp.Eras = eras;
        configure?.Invoke(options);
        return LoopbackMcpHost.StartAsync(
            services =>
            {
                services.AddSingleton(rig.Methods);
                services.AddApiLite();
                services.AddSingleton(options);
            },
            routes => McpEndpoint.Map(routes, LegacyPinHost.Registration, options));
    }

    internal static HttpClient ClientOf(LoopbackMcpHost host) =>
        new() { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(10) };
}
