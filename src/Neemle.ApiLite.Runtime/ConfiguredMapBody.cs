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

        var bytes = await RequestBody.ReadDeclaredAsync(request, request.HttpContext.RequestAborted);
        return bytes is null ? NotRead : Admit(bytes, container, allowsStringArrayValues, allowsObjectValues);
    }

    // The same for a request body that is already bytes: UTF-8, as a body whose content type declares no charset is
    // read.
    public static ConfiguredMapBody Read(
        byte[] utf8, string container, bool allowsStringArrayValues, bool allowsObjectValues)
    {
        ArgumentNullException.ThrowIfNull(utf8);
        ArgumentNullException.ThrowIfNull(container);

        var text = RequestBody.Utf8Text(utf8);
        return text is null ? NotRead : Admit(text, container, allowsStringArrayValues, allowsObjectValues);
    }

    private static ConfiguredMapBody Admit(
        byte[] bytes, string container, bool allowsStringArrayValues, bool allowsObjectValues)
    {
        JsonDocument parsed;
        try { parsed = JsonDocument.Parse(bytes); }
        catch (JsonException) { return NotRead; }

        using var body = parsed;
        if (!JsonText.IsWellFormed(body.RootElement)) return NotRead;
        if (body.RootElement.ValueKind != JsonValueKind.Object) return new(ConfiguredMapBodyStatus.NotAnObject, null, null);
        if (!McpArgs.TryConfiguredMap(
                body.RootElement, container, allowsStringArrayValues, allowsObjectValues, out var supplied, out var refusal))
            return new(ConfiguredMapBodyStatus.Refused, null, refusal);
        if (JsonText.Fault(bytes) is not null) return NotRead;
        return supplied is null
            ? new(ConfiguredMapBodyStatus.Absent, null, null)
            : new(ConfiguredMapBodyStatus.Supplied, supplied, null);
    }

    private static ConfiguredMapBody NotRead => new(ConfiguredMapBodyStatus.Unreadable, null, null);
}
