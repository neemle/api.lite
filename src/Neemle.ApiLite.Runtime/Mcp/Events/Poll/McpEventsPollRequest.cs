using System.Text.Json;

namespace Neemle.ApiLite;

internal sealed record McpEventsPollRequest(
    string Name, JsonElement Arguments, string? Cursor, int? MaxEvents, int? MaxAgeMs)
{
    private static readonly JsonElement NoArguments = JsonElement.Parse("{}");

    internal static McpEventsPollRequest Parse(JsonElement root, bool paged = true)
    {
        RefuseRepeated(root, paged ? "maxEvents" : "heartbeatMs");
        if (!root.TryGetProperty("params", out var found) || found.ValueKind != JsonValueKind.Object)
            throw McpEventRefusedException.Invalid("params");
        var name = Member(found, "name") is { ValueKind: JsonValueKind.String } given
            ? given.GetString()!
            : throw McpEventRefusedException.Invalid("name");
        var maxEvents = paged ? Whole(found, "maxEvents") : null;
        return new(name, Given(found), From(found), maxEvents, Whole(found, "maxAgeMs"));
    }

    internal McpEventRead Read(string type, McpCaller caller) => new(type)
    {
        Arguments = Arguments,
        Cursor = Cursor,
        MaxEvents = MaxEvents,
        MaxAge = MaxAgeMs is { } age ? TimeSpan.FromMilliseconds(age) : null,
        Caller = caller,
    };

    internal static JsonElement? Member(JsonElement parameters, string member) =>
        parameters.TryGetProperty(member, out var value) && value.ValueKind != JsonValueKind.Null ? value : null;

    private static void RefuseRepeated(JsonElement root, string own)
    {
        if (McpJsonRpc.RepeatedParameter(root, "name", "arguments", "cursor", "maxAgeMs", own) is { } twice)
            throw McpEventRefusedException.Invalid(twice);
    }

    private static JsonElement Given(JsonElement parameters) =>
        McpEventArguments.Present(Member(parameters, "arguments")) ?? NoArguments;

    private static string? From(JsonElement parameters) => Member(parameters, "cursor") switch
    {
        null => null,
        { ValueKind: JsonValueKind.String } cursor => cursor.GetString(),
        _ => throw McpEventRefusedException.Invalid("cursor"),
    };

    private static int? Whole(JsonElement parameters, string member)
    {
        if (Member(parameters, member) is not { } value) return null;
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            ? number
            : throw McpEventRefusedException.Invalid(member);
    }
}
