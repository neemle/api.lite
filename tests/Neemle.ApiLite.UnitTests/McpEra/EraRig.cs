using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;

namespace Neemle.ApiLite.Tests;

internal sealed record EraAnswer(int Status, string Body, IReadOnlyList<string> Served);

internal sealed class EraRig
{
    internal const string LegacyServed = "legacy";

    private readonly List<string> served = [];

    internal EraRig(IReadOnlyDictionary<string, McpModernHandler>? handlers = null)
    {
        var spies = new Dictionary<string, McpModernHandler>(StringComparer.Ordinal);
        foreach (var method in new[] { "tools/list", "tools/call", "server/discover" })
            spies[method] = call =>
            {
                served.Add("modern:" + call.Method + ":" + call.Id + ":" + call.Caller.UserId);
                return Task.FromResult(McpEraResult.Json(200, "{\"spy\":\"" + call.Method + "\"}"));
            };
        Methods = new McpModernMethodTable(handlers ?? spies);
    }

    internal bool ReadLegacyBody { get; init; }

    // APIL-86: a modern request carries Mcp-Method (and Mcp-Name for a name-bearing method), which the rig copies from the
    // body unless the caller names the header itself or sets this switch.
    internal bool OmitMcpHeaders { get; init; }

    // A modern request carries the protocol version and the client capabilities under params._meta, which the rig adds
    // to a body that lacks them unless this switch is set.
    internal bool OmitMeta { get; init; }

    internal string? Scheme { get; init; }

    internal string? Host { get; init; }

    internal IReadOnlyList<string> AllowedOrigins { get; init; } = [];

    internal McpModernMethodTable Methods { get; }

    internal IServiceProvider? Services { get; init; }

    internal IReadOnlyList<string> ServedLog => served;

    internal Func<HttpContext, McpCaller?> Authenticate { get; init; } = _ => new McpCaller("caller-1");

    internal static Task<EraAnswer> NamedAsync(
        IServiceProvider services, string method, McpModernHandler handler, string body, string[] names)
    {
        var handlers = new Dictionary<string, McpModernHandler> { [method] = McpEventsGate.Guard(handler) };
        var rig = new EraRig(handlers) { Services = services };
        return rig.RunAsync(McpEras.Both, body, [("MCP-Protocol-Version", ["2026-07-28"]), ("Mcp-Name", names)]);
    }

    internal async Task<EraAnswer> RunAsync(
        McpEras eras, string? body, IEnumerable<(string Name, string[] Values)>? headers = null,
        string? contentType = "application/json", Stream? requestBody = null, StrongBox<int>? parses = null)
    {
        served.Clear();
        var services = new ServiceCollection().AddLogging();
        if (AllowedOrigins.Count > 0)
        {
            var options = new ApiLiteOptions();
            foreach (var origin in AllowedOrigins) options.Mcp.AllowedOrigins.Add(origin);
            services.AddSingleton(options);
        }

        var context = new DefaultHttpContext { RequestServices = Services ?? services.BuildServiceProvider() };
        if (Scheme is not null) context.Request.Scheme = Scheme;
        if (Host is not null) context.Request.Host = new HostString(Host);
        if (parses is not null) context.Items[McpJsonRpc.ParseCountItem] = parses;
        var supplied = (headers ?? []).ToList();
        if (!OmitMeta && body is not null && SaysModern(supplied)) body = ModernMeta.Complete(body);
        context.Request.Method = "POST";
        context.Request.ContentType = contentType;
        context.Request.Body = requestBody ?? new MemoryStream(Encoding.UTF8.GetBytes(body ?? ""));
        if (!OmitMcpHeaders) supplied.AddRange(CopiedFrom(body, supplied));
        foreach (var (name, values) in supplied) context.Request.Headers[name] = new StringValues(values);
        using var response = new MemoryStream();
        context.Response.Body = response;

        var result = await McpEraRouter.ServeAsync(
            context, eras, Methods, Authenticate,
            (caller, peek) =>
            {
                served.Add(LegacyServed + ":" + caller.UserId + (ReadLegacyBody ? ":" + ReadMethod(peek) : ""));
                return Task.FromResult(Results.Text("legacy-served", "text/plain"));
            });
        await result.ExecuteAsync(context);
        return new EraAnswer(context.Response.StatusCode, Encoding.UTF8.GetString(response.ToArray()), [.. served]);
    }

    private static IEnumerable<(string Name, string[] Values)> CopiedFrom(
        string? body, List<(string Name, string[] Values)> supplied)
    {
        if (body is null) yield break;
        using var document = ParseOrNull(body);
        if (document?.RootElement is not { ValueKind: JsonValueKind.Object } root) yield break;
        if (root.TryGetProperty("method", out var method) && method.ValueKind == JsonValueKind.String
            && method.GetString() is { Length: > 0 } text && !Has(supplied, "Mcp-Method"))
        {
            yield return ("Mcp-Method", [text]);
            if (text is "tools/call" or "resources/read" or "prompts/get" && !Has(supplied, "Mcp-Name")
                && root.TryGetProperty("params", out var parameters) && parameters.ValueKind == JsonValueKind.Object
                && parameters.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String
                && name.GetString() is { Length: > 0 } nameText)
                yield return ("Mcp-Name", [nameText]);
        }
    }

    private static bool SaysModern(List<(string Name, string[] Values)> supplied) => supplied.Any(header =>
        string.Equals(header.Name, "MCP-Protocol-Version", StringComparison.OrdinalIgnoreCase)
        && header.Values is ["2026-07-28"]);

    private static bool Has(List<(string Name, string[] Values)> supplied, string name) =>
        supplied.Any(header => string.Equals(header.Name, name, StringComparison.OrdinalIgnoreCase));

    private static JsonDocument? ParseOrNull(string body)
    {
        try { return JsonDocument.Parse(body); }
        catch (JsonException) { return null; }
    }

    private static string? ReadMethod(McpEraPeek peek) => peek.Document!.RootElement.GetProperty("method").GetString();
}
