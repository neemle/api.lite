using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

internal static class PollWire
{
    internal const string DefaultName = "orders";

    internal const string Head = """{"jsonrpc":"2.0","id":1,"result":{"resultType":"complete","events":[""";

    internal const string At = ""","name":"orders","timestamp":"2026-01-01T00:00:00+00:00","data":""";

    internal const string RegionA = "{\"region\":\"a\"}";

    internal const string RegionB = "{\"region\":\"b\"}";

    internal static string Params(string? cursor = null, string more = "", string name = DefaultName) =>
        "{\"name\":" + Quoted(name) + ",\"cursor\":" + Quoted(cursor) + (more.Length == 0 ? "" : "," + more) + "}";

    internal static string Quoted(string? text) => JsonSerializer.Serialize(text);

    internal static string Event(int number) =>
        "{\"eventId\":\"evt_" + number + "\"" + At + "{\"n\":" + number + "}}";

    internal static string Failure(int code, string message) =>
        "{\"jsonrpc\":\"2.0\",\"id\":1,\"error\":{\"code\":" + code + ",\"message\":\"" + message + "\"}}";

    internal static string Exhausted(int max) =>
        "{\"jsonrpc\":\"2.0\",\"id\":1,\"error\":{\"code\":-32025,\"message\":\"ResourceExhausted\","
        + "\"data\":{\"limit\":\"streams\",\"max\":" + max + "}}}";

    internal static string Completed(string id) =>
        "{\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"result\":{\"resultType\":\"complete\",\"_meta\":{"
        + "\"io.modelcontextprotocol/subscriptionId\":" + id + "}}}";

    internal static JsonElement Result(string body)
    {
        using var document = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 128 });
        Assert.True(document.RootElement.TryGetProperty("result", out var result), body);
        return result.Clone();
    }
}
