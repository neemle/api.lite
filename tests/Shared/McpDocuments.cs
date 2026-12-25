using System.Text.Json;

namespace Neemle.ApiLite.Tests;

internal static class McpDocuments
{
    internal static readonly JsonDocumentOptions AnyDepth = new() { MaxDepth = 256 };

    internal static JsonElement Of(string value) => JsonDocument.Parse("{\"a\":" + value + "}", AnyDepth).RootElement;

    internal static string Arrays(int levels) => new string('[', levels) + new string(']', levels);

    internal static string Objects(int levels) =>
        string.Concat(Enumerable.Repeat("{\"k\":", levels)) + "1" + new string('}', levels);

    internal static bool Element(JsonElement element, string path, out string? value, out string error)
    {
        value = McpArgs.Str(element, "a");
        error = "";
        return true;
    }
}
