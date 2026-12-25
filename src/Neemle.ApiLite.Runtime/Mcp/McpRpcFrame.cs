using System.Text;
using System.Text.Json;

namespace Neemle.ApiLite;

internal static class McpRpcFrame
{
    internal static string Write(string id, string member, Action<Utf8JsonWriter> body) => Value(id, member, writer =>
    {
        writer.WriteStartObject();
        body(writer);
        writer.WriteEndObject();
    });

    internal static string Value(string id, string member, Action<Utf8JsonWriter> value)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("jsonrpc", "2.0");
            writer.WritePropertyName("id");
            writer.WriteRawValue(id);
            writer.WritePropertyName(member);
            value(writer);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
