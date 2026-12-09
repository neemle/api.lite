using System.Runtime.ExceptionServices;
using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

// The request body, read and parsed once for the era decision. The router owns it and disposes it after the serving
// path has returned its result: the serving path reads Document (null: no body, or one that does not parse) and never
// parses the body again.
internal sealed class McpEraPeek : IDisposable
{
    private readonly ExceptionDispatchInfo? readFailure;

    private McpEraPeek(JsonDocument? document, string id, string? metaVersion, ExceptionDispatchInfo? readFailure)
    {
        Document = document;
        Id = id;
        MetaVersion = metaVersion;
        this.readFailure = readFailure;
    }

    internal JsonDocument? Document { get; }

    internal string Id { get; }

    internal string? MetaVersion { get; }

    internal static async Task<McpEraPeek> ReadAsync(HttpContext context)
    {
        byte[]? bytes;
        try
        {
            bytes = await RequestBody.ReadUtf8Async(context.Request.Body, context.RequestAborted);
        }
        catch (Exception failure)
        {
            // A body that cannot be read (the server's size refusal, an abort) is no JSON parse failure: it reaches
            // the router, which rethrows it on every era.
            return new McpEraPeek(null, "null", null, ExceptionDispatchInfo.Capture(failure));
        }

        var document = McpJsonRpc.ParseBody(context, bytes);
        if (document is null) return new McpEraPeek(null, "null", null, null);
        try
        {
            var root = document.RootElement;
            var meta = Member(Member(Member(root, "params"), "_meta"), McpJsonRpc.ProtocolVersionMetaKey);
            return new McpEraPeek(
                document,
                McpRpcId.Read(root, scalarOnly: true) ?? "null",
                meta is { ValueKind: JsonValueKind.String } version ? version.GetString() : null,
                null);
        }
        catch (InvalidOperationException)
        {
            // A string that is not valid UTF-16 (a lone surrogate escape) cannot be read: no marker, no id.
            return new McpEraPeek(document, "null", null, null);
        }
    }

    internal void ThrowIfReadFailed() => readFailure?.Throw();

    public void Dispose() => Document?.Dispose();

    private static JsonElement? Member(JsonElement? parent, string name) =>
        parent is { ValueKind: JsonValueKind.Object } element && element.TryGetProperty(name, out var child) ? child : null;
}
