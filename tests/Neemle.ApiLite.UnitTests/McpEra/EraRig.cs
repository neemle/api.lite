using System.Runtime.CompilerServices;
using System.Text;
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

    internal McpModernMethodTable Methods { get; }

    internal IReadOnlyList<string> ServedLog => served;

    internal Func<HttpContext, McpCaller?> Authenticate { get; init; } = _ => new McpCaller("caller-1");

    internal async Task<EraAnswer> RunAsync(
        McpEras eras, string? body, IEnumerable<(string Name, string[] Values)>? headers = null,
        string? contentType = "application/json", Stream? requestBody = null, StrongBox<int>? parses = null)
    {
        served.Clear();
        var context = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider(),
        };
        if (parses is not null) context.Items[McpJsonRpc.ParseCountItem] = parses;
        context.Request.Method = "POST";
        context.Request.ContentType = contentType;
        context.Request.Body = requestBody ?? new MemoryStream(Encoding.UTF8.GetBytes(body ?? ""));
        foreach (var (name, values) in headers ?? []) context.Request.Headers[name] = new StringValues(values);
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

    private static string? ReadMethod(McpEraPeek peek) => peek.Document!.RootElement.GetProperty("method").GetString();
}
