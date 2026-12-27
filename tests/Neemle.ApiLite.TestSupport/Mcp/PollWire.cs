using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

internal static class PollWire
{
    internal const string DefaultName = "orders";

    internal const string Head = """{"jsonrpc":"2.0","id":1,"result":{"resultType":"complete","events":[""";

    internal const string At = ""","name":"orders","timestamp":"2026-01-01T00:00:00+00:00","data":""";

    internal static string Params(string? cursor = null, string more = "", string name = DefaultName) =>
        "{\"name\":" + Quoted(name) + ",\"cursor\":" + Quoted(cursor) + (more.Length == 0 ? "" : "," + more) + "}";

    internal static string Request(string method, string? parameters, string id = "1")
    {
        var tail = parameters is null ? "" : ",\"params\":" + parameters;
        return $"{{\"jsonrpc\":\"2.0\",\"id\":{id},\"method\":\"{method}\"{tail}}}";
    }

    internal static string DeliveryData(string mode) =>
        "{\"feature\":\"deliveryMode\",\"value\":\"" + mode + "\"}";

    internal static string NoDelivery(string mode) =>
        "{\"jsonrpc\":\"2.0\",\"id\":1,\"error\":{\"code\":-32026,\"message\":\"Unsupported\","
        + "\"data\":" + DeliveryData(mode) + "}}";

    internal static string Cursor(string body) => Result(body).GetProperty("cursor").GetString()!;

    internal static string Quoted(string? text) => JsonSerializer.Serialize(text);

    internal static string Event(int number) =>
        "{\"eventId\":\"evt_" + number + "\"" + At + "{\"n\":" + number + "}}";

    internal static string Failure(int code, string message) =>
        "{\"jsonrpc\":\"2.0\",\"id\":1,\"error\":{\"code\":" + code + ",\"message\":\"" + message + "\"}}";

    internal static JsonElement Result(string body)
    {
        using var document = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 128 });
        Assert.True(document.RootElement.TryGetProperty("result", out var result), body);
        return result.Clone();
    }
}
