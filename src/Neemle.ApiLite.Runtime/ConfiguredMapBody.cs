using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

public enum ConfiguredMapBodyStatus
{
    // The container was sent and admitted; Value holds it.
    Supplied,

    // The body is a JSON object with no container, or with the container sent as null.
    Absent,

    // The body is not one well-formed JSON document (an empty body included).
    Unreadable,

    // The body is well-formed JSON but not an object.
    NotAnObject,

    // The container was sent and refused; Refusal is the same sentence the MCP binder answers with.
    Refused,
}

// A configured-field container read from a request body by an action that reads its own body: the action declares no
// body parameter, so the OpenAPI document states no request body for it, and it answers each status with its own
// words. The container is admitted exactly as an MCP argument of that name is (McpArgs.TryConfiguredMap).
public readonly record struct ConfiguredMapBody(
    ConfiguredMapBodyStatus Status, IReadOnlyDictionary<string, object?>? Value, string? Refusal)
{
    public static async Task<ConfiguredMapBody> ReadAsync(
        HttpRequest request, string container, bool allowsStringArrayValues, bool allowsObjectValues)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(container);

        if (!RequestBody.TryCharset(request.ContentType, lenient: true, out var charset)) return NotRead;
        var bytes = await RequestBody.ReadUtf8Async(request.Body, request.HttpContext.RequestAborted, charset);
        if (bytes is null) return NotRead;
        JsonDocument parsed;
        try { parsed = JsonDocument.Parse(bytes); }
        catch (JsonException) { return NotRead; }

        using var body = parsed;
        if (!JsonText.IsWellFormed(body.RootElement)) return NotRead;
        if (body.RootElement.ValueKind != JsonValueKind.Object) return new(ConfiguredMapBodyStatus.NotAnObject, null, null);
        if (!McpArgs.TryConfiguredMap(
                body.RootElement, container, allowsStringArrayValues, allowsObjectValues, out var supplied, out var refusal))
            return new(ConfiguredMapBodyStatus.Refused, null, refusal);
        if (JsonText.RepeatsMember(bytes)) return NotRead;
        return supplied is null
            ? new(ConfiguredMapBodyStatus.Absent, null, null)
            : new(ConfiguredMapBodyStatus.Supplied, supplied, null);
    }

    private static ConfiguredMapBody NotRead => new(ConfiguredMapBodyStatus.Unreadable, null, null);
}
