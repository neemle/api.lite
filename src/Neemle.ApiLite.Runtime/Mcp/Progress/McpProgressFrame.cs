using System.Buffers;
using System.Text;
using System.Text.Json;

namespace Neemle.ApiLite;

internal static class McpProgressFrame
{
    internal const string Method = "notifications/progress";

    internal const int MaxMessageChars = 4096;

    internal static ReadOnlyMemory<byte> Notification(string token, double progress, double? total, string? message)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("jsonrpc", "2.0");
            writer.WriteString("method", Method);
            writer.WriteStartObject("params");
            writer.WritePropertyName("progressToken");
            writer.WriteRawValue(token);
            writer.WriteNumber("progress", progress);
            if (total is { } size && double.IsFinite(size) && size >= 0) writer.WriteNumber("total", size);
            if (Text(message) is { } text) writer.WriteString("message", text);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return buffer.WrittenMemory;
    }

    internal static string Neutralized(string text)
    {
        if (McpMarkupLeakGate.Scan(text, []) is null) return text;
        var quoted = McpMarkupLeakGate.QuotationMask(text);
        var safe = new StringBuilder(text.Length);
        for (var at = 0; at < text.Length; at++)
        {
            if (text[at] == '<' && !quoted[at])
                safe.Append("&lt;");
            else
                safe.Append(text[at]);
        }

        return safe.ToString();
    }

    private static string? Text(string? message) => message is null ? null : Clean(Capped(message));

    private static string? Clean(string text) => WellFormed(text) ? Neutralized(text) : null;

    private static string Capped(string text) => text.Length <= MaxMessageChars
        ? text
        : text[..(char.IsHighSurrogate(text[MaxMessageChars - 1]) ? MaxMessageChars - 1 : MaxMessageChars)];

    private static bool WellFormed(string text)
    {
        for (var at = 0; at < text.Length;)
        {
            if (Rune.DecodeFromUtf16(text.AsSpan(at), out _, out var used) != OperationStatus.Done) return false;
            at += used;
        }

        return true;
    }
}
