using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

internal static class McpEventsPollAnswer
{
    internal const int InvalidParams = -32602;
    internal const int InternalError = -32603;
    internal const int NotFound = -32023;
    internal const int Forbidden = -32024;
    internal const int Unsupported = -32026;
    internal const string NotFoundText = "NotFound";
    internal const string ForbiddenText = "Forbidden";
    internal const string InternalText = "Internal error";

    internal static IResult Error(string id, int code, string message) => Json(McpWire.RpcError(id, code, message));

    internal static IResult Refused(string id, McpEventRefusedException refused) =>
        Error(id, InvalidParams, refused.Message);

    internal static IResult Failed(string id) => Error(id, InternalError, InternalText);

    internal static IResult NoDelivery(string id, string mode) => DataError(
        id, StatusCodes.Status200OK, Unsupported, nameof(Unsupported), writer => DeliveryMode(writer, mode));

    internal static IResult DataError(
        string id, int status, int code, string message, Action<Utf8JsonWriter> data) =>
        McpEraResult.Json(status, Frame(id, "error", writer => Members(writer, code, message, data)));

    internal static void Members(Utf8JsonWriter writer, int code, string message, Action<Utf8JsonWriter>? data)
    {
        writer.WriteNumber("code", code);
        writer.WriteString("message", message);
        if (data is null) return;
        writer.WriteStartObject("data");
        data(writer);
        writer.WriteEndObject();
    }

    internal static void DeliveryMode(Utf8JsonWriter writer, string mode)
    {
        writer.WriteString("feature", "deliveryMode");
        writer.WriteString("value", mode);
    }

    internal static void Occurrence(Utf8JsonWriter writer, string name, McpEventOccurrence occurrence)
    {
        writer.WriteString("eventId", occurrence.EventId);
        writer.WriteString("name", name);
        writer.WriteString("timestamp", occurrence.Timestamp);
        writer.WritePropertyName("data");
        AsPublished(writer, occurrence.Data);
    }

    internal static IResult Batch(string id, string type, McpEventBatch batch, int nextPollMs) =>
        Json(Frame(id, "result", writer =>
        {
            writer.WriteString(McpModernToolsCall.ResultType, McpModernToolsCall.Complete);
            Events(writer, McpEventText.Render(type), batch.Events);
            writer.WriteString("cursor", batch.Cursor);
            writer.WriteBoolean("truncated", batch.Truncated);
            writer.WriteBoolean("hasMore", batch.HasMore);
            writer.WriteNumber("nextPollMs", nextPollMs);
        }));

    private static IResult Json(string body) => McpEraResult.Json(StatusCodes.Status200OK, body);

    private static string Frame(string id, string member, Action<Utf8JsonWriter> body)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("jsonrpc", "2.0");
            writer.WritePropertyName("id");
            writer.WriteRawValue(id);
            writer.WriteStartObject(member);
            body(writer);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void Events(Utf8JsonWriter writer, string name, IReadOnlyList<McpEventOccurrence> occurrences)
    {
        writer.WriteStartArray("events");
        foreach (var occurrence in occurrences)
        {
            writer.WriteStartObject();
            Occurrence(writer, name, occurrence);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static void AsPublished(Utf8JsonWriter writer, JsonElement data)
    {
        var bytes = JsonMarshal.GetRawUtf8Value(data);
        if (Strict(bytes)) writer.WriteRawValue(bytes, skipInputValidation: true);
        else data.WriteTo(writer);
    }

    private static bool Strict(ReadOnlySpan<byte> bytes)
    {
        var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { MaxDepth = int.MaxValue });
        try
        {
            while (reader.Read())
            {
            }

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
