using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

internal sealed record McpEventsPollRequest(
    string Name, JsonElement Arguments, string? Cursor, int? MaxEvents, int? MaxAgeMs)
{
    private static readonly JsonElement NoArguments = JsonElement.Parse("{}");

    internal static IResult? HeaderRefusal(McpModernCall call)
    {
        var header = McpRequestHeaderChecks.NameHeader;
        var values = call.Http.Request.Headers[header];
        if (values.Count != 1 || string.IsNullOrEmpty(values[0]))
            return McpRequestHeaderChecks.Missing(header, call.Id);
        return Named(call.Root) is { } name && !string.Equals(name, values[0], StringComparison.Ordinal)
            ? McpRequestHeaderChecks.Mismatch(header, call.Id)
            : null;
    }

    internal static McpEventsPollRequest Parse(JsonElement root)
    {
        var found = Params(root);
        var name = Named(root) ?? throw McpEventRefusedException.Invalid("name");
        return new(name, Given(found), From(found), Whole(found, "maxEvents"), Whole(found, "maxAgeMs"));
    }

    internal static JsonElement Params(JsonElement root) =>
        root.TryGetProperty("params", out var found) && found.ValueKind == JsonValueKind.Object
            ? found
            : throw McpEventRefusedException.Invalid("params");

    internal McpEventRead Read(string type, McpCaller caller) => new(type)
    {
        Arguments = Arguments,
        Cursor = Cursor,
        MaxEvents = MaxEvents,
        MaxAge = MaxAgeMs is { } age ? TimeSpan.FromMilliseconds(age) : null,
        Caller = caller,
    };

    internal static string? Named(JsonElement root) =>
        root.TryGetProperty("params", out var parameters) && parameters.ValueKind == JsonValueKind.Object
            && parameters.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String
            ? name.GetString()
            : null;

    internal static JsonElement? Member(JsonElement parameters, string member) =>
        parameters.TryGetProperty(member, out var value) && value.ValueKind != JsonValueKind.Null ? value : null;

    internal static JsonElement Given(JsonElement parameters) => Member(parameters, "arguments") switch
    {
        null => NoArguments,
        { ValueKind: JsonValueKind.Object } arguments => arguments,
        _ => throw new McpEventRefusedException("arguments", "Invalid params: arguments is not an object"),
    };

    internal static string? From(JsonElement parameters) => Member(parameters, "cursor") switch
    {
        null => null,
        { ValueKind: JsonValueKind.String } cursor => cursor.GetString(),
        _ => throw McpEventRefusedException.Invalid("cursor"),
    };

    internal static int? Whole(JsonElement parameters, string member)
    {
        if (Member(parameters, member) is not { } value) return null;
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            ? number
            : throw McpEventRefusedException.Invalid(member);
    }
}
