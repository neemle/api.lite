using System.Text;
using System.Text.Json;

namespace Neemle.ApiLite.Tests;

// A modern request of a test, completed with the two fields every request carries under params._meta. Only what is
// missing is added, after the brace of the object it belongs to, so every other byte stays as the test wrote it. A body
// that is no JSON object with an id, or whose params or _meta is no object, is left as it is.
internal static class ModernMeta
{
    private const string VersionKey = "io.modelcontextprotocol/protocolVersion";
    private const string CapabilitiesKey = "io.modelcontextprotocol/clientCapabilities";
    private const string Version = "\"" + VersionKey + "\":\"2026-07-28\"";
    private const string Capabilities = "\"" + CapabilitiesKey + "\":{}";

    // Whether a header line marks its request modern: the name in any casing, the version exactly.
    internal static bool SaysModern(string header, string value) =>
        string.Equals(header, "MCP-Protocol-Version", StringComparison.OrdinalIgnoreCase) && value == "2026-07-28";

    internal static string Complete(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return InRequest(body, document.RootElement);
        }
        catch (JsonException)
        {
            return body;
        }
        catch (InvalidOperationException)
        {
            // A member name that is not valid UTF-16 cannot be read.
            return body;
        }
    }

    // A request is an object with an id. Its params is added whole where it has none.
    private static string InRequest(string body, JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("id", out _)) return body;
        if (!root.TryGetProperty("params", out var parameters))
            return Insert(body, "\"params\":{\"_meta\":{" + Version + "," + Capabilities + "}}");
        return parameters.ValueKind == JsonValueKind.Object ? InParams(body, parameters) : body;
    }

    private static string InParams(string body, JsonElement parameters)
    {
        if (!parameters.TryGetProperty("_meta", out var meta))
            return Insert(body, "\"_meta\":{" + Version + "," + Capabilities + "}", "params");
        return meta.ValueKind == JsonValueKind.Object ? InMeta(body, meta) : body;
    }

    private static string InMeta(string body, JsonElement meta)
    {
        var missing = new List<string>();
        if (!meta.TryGetProperty(VersionKey, out _)) missing.Add(Version);
        if (!meta.TryGetProperty(CapabilitiesKey, out _)) missing.Add(Capabilities);
        return missing.Count == 0 ? body : Insert(body, string.Join(',', missing), "params", "_meta");
    }

    // Puts the members first into the object at the path of member names from the root.
    private static string Insert(string body, string members, params string[] path)
    {
        var utf8 = Encoding.UTF8.GetBytes(body);
        var at = Inside(utf8, path);
        var rest = Encoding.UTF8.GetString(utf8, at, utf8.Length - at);
        var comma = rest.TrimStart().StartsWith('}') ? "" : ",";
        return Encoding.UTF8.GetString(utf8, 0, at) + members + comma + rest;
    }

    // The byte after the opening brace of the object at the path, the last one of a repeated name, as it is read.
    private static int Inside(byte[] utf8, string[] path)
    {
        var reader = new Utf8JsonReader(utf8);
        var names = new Dictionary<int, string?>();
        var found = -1;
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.PropertyName && reader.CurrentDepth <= path.Length)
                names[reader.CurrentDepth] = reader.GetString();
            else if (reader.TokenType == JsonTokenType.StartObject && reader.CurrentDepth == path.Length
                     && Matches(names, path))
                found = (int)reader.TokenStartIndex + 1;
        }

        return found;
    }

    private static bool Matches(Dictionary<int, string?> names, string[] path)
    {
        for (var depth = 0; depth < path.Length; depth++)
            if (names.GetValueOrDefault(depth + 1) != path[depth]) return false;
        return true;
    }
}
