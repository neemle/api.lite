using System.ComponentModel;
using System.Text.Json;

namespace Neemle.ApiLite;

// The arguments object of one tools/call, as a host reads it: the names it carries and the string value of one of them.
// The JSON node behind it is read by the library and by the code the generator emits, never by the host; Json is there
// for those two and is hidden from completion.
public readonly struct McpArguments
{
    private readonly JsonElement json;

    public McpArguments(JsonElement json) => this.json = json;

    [EditorBrowsable(EditorBrowsableState.Never)]
    public JsonElement Json => json;

    // An absent arguments member and any value that is not a JSON object carry no names.
    public IReadOnlyList<string> Names => [.. McpArgs.ArgumentNames(json)];

    public bool Has(string name) => json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out _);

    // The value of a string argument; null when the argument is absent, null, or not a JSON string.
    public string? String(string name) => McpArgs.Str(json, name);
}
