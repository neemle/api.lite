using System.Text;
using System.Text.Json;

namespace Neemle.Api.Lite;

public static class McpWire
{
    public static string Envelope(string id, string resultJson)
    {
        using var ms = new MemoryStream();
        using var w = new Utf8JsonWriter(ms);
        w.WriteStartObject();
        w.WriteString("jsonrpc", "2.0");
        w.WritePropertyName("id"); w.WriteRawValue(id);
        w.WritePropertyName("result"); w.WriteRawValue(resultJson);
        w.WriteEndObject(); w.Flush();
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    public static string ToToolResult<T>(
        string id, Outcome<T> outcome, Func<T?, string> onOk, Func<T?, string>? onStructured = null) =>
        outcome.Error is { } e
            ? ToolError(id, e.Message, BuildToolErrorEnvelope(e.Kind, e.Message))
            : ToolText(id, onOk(outcome.Value), onStructured?.Invoke(outcome.Value));

    public static string BuildToolErrorEnvelope(OutcomeErrorKind kind, string message)
    {
        using var ms = new MemoryStream();
        using var w = new Utf8JsonWriter(ms);
        w.WriteStartObject();
        w.WriteNumber("schemaVersion", 1);
        w.WriteString("type", "tool_error");
        w.WriteString("kind", kind switch
        {
            OutcomeErrorKind.Validation => "validation",
            OutcomeErrorKind.Forbidden => "forbidden",
            OutcomeErrorKind.NotFound => "notFound",
            OutcomeErrorKind.Conflict => "conflict",
            _ => "validation",
        });
        w.WriteString("message", message);
        w.WriteEndObject();
        w.Flush();
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    public static string ToolText(string id, string text, string? structuredContentJson = null)
    {
        using var ms = new MemoryStream();
        using var w = new Utf8JsonWriter(ms);
        w.WriteStartObject();
        w.WriteString("jsonrpc", "2.0");
        w.WritePropertyName("id"); w.WriteRawValue(id);
        w.WritePropertyName("result"); w.WriteStartObject();
        w.WritePropertyName("content"); w.WriteStartArray();
        w.WriteStartObject(); w.WriteString("type", "text"); w.WriteString("text", text); w.WriteEndObject();
        w.WriteEndArray();
        if (structuredContentJson is not null)
        {
            w.WritePropertyName("structuredContent");
            w.WriteRawValue(structuredContentJson);
        }
        w.WriteEndObject(); w.WriteEndObject(); w.Flush();
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    public static string ToolError(string id, string message, string? structuredContentJson = null)
    {
        using var ms = new MemoryStream();
        using var w = new Utf8JsonWriter(ms);
        w.WriteStartObject();
        w.WriteString("jsonrpc", "2.0");
        w.WritePropertyName("id"); w.WriteRawValue(id);
        w.WritePropertyName("result"); w.WriteStartObject(); w.WriteBoolean("isError", true);
        w.WritePropertyName("content"); w.WriteStartArray();
        w.WriteStartObject(); w.WriteString("type", "text"); w.WriteString("text", message); w.WriteEndObject();
        w.WriteEndArray();
        if (structuredContentJson is not null)
        {
            w.WritePropertyName("structuredContent");
            w.WriteRawValue(structuredContentJson);
        }
        w.WriteEndObject(); w.WriteEndObject(); w.Flush();
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    public static string WithNotice(string response, string field, string code, string messageKey, string message, string prose)
    {
        using var doc = JsonDocument.Parse(response);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Object)
            return response;

        using var ms = new MemoryStream();
        using var w = new Utf8JsonWriter(ms);
        w.WriteStartObject();
        foreach (var top in root.EnumerateObject())
        {
            if (top.Name != "result") { top.WriteTo(w); continue; }
            w.WritePropertyName("result");
            w.WriteStartObject();
            var sawContent = false;
            var sawStructured = false;
            foreach (var p in result.EnumerateObject())
            {
                if (p.Name == "content" && p.Value.ValueKind == JsonValueKind.Array)
                {
                    sawContent = true;
                    w.WritePropertyName("content");
                    w.WriteStartArray();
                    foreach (var item in p.Value.EnumerateArray()) item.WriteTo(w);
                    WriteProse(w, prose);
                    w.WriteEndArray();
                }
                else if (p.Name == "structuredContent" && p.Value.ValueKind == JsonValueKind.Object)
                {
                    sawStructured = true;
                    w.WritePropertyName("structuredContent");
                    w.WriteStartObject();
                    foreach (var s in p.Value.EnumerateObject())
                        if (s.Name != field) s.WriteTo(w);
                    WriteNotice(w, field, code, messageKey, message);
                    w.WriteEndObject();
                }
                else p.WriteTo(w);
            }
            if (!sawContent)
            {
                w.WritePropertyName("content");
                w.WriteStartArray();
                WriteProse(w, prose);
                w.WriteEndArray();
            }
            if (!sawStructured)
            {
                w.WritePropertyName("structuredContent");
                w.WriteStartObject();
                WriteNotice(w, field, code, messageKey, message);
                w.WriteEndObject();
            }
            w.WriteEndObject();
        }
        w.WriteEndObject();
        w.Flush();
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static void WriteProse(Utf8JsonWriter w, string prose)
    {
        w.WriteStartObject(); w.WriteString("type", "text"); w.WriteString("text", prose); w.WriteEndObject();
    }

    private static void WriteNotice(Utf8JsonWriter w, string field, string code, string messageKey, string message)
    {
        w.WritePropertyName(field);
        w.WriteStartObject();
        w.WriteString("code", code);
        w.WriteString("messageKey", messageKey);
        w.WriteString("message", message);
        w.WriteEndObject();
    }

    public static string RpcError(string id, int code, string message)
    {
        using var ms = new MemoryStream();
        using var w = new Utf8JsonWriter(ms);
        w.WriteStartObject();
        w.WriteString("jsonrpc", "2.0");
        w.WritePropertyName("id"); w.WriteRawValue(id);
        w.WritePropertyName("error"); w.WriteStartObject(); w.WriteNumber("code", code); w.WriteString("message", message); w.WriteEndObject();
        w.WriteEndObject(); w.Flush();
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    public static string J(string s)
    {
        var sb = new StringBuilder(s.Length + 8);
        foreach (var c in s)
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                    else sb.Append(c);
                    break;
            }
        return sb.ToString();
    }
}
