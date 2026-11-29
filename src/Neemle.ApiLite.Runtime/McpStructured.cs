using System.ComponentModel;
using Neemle.JsonLite;

namespace Neemle.ApiLite;

// The structuredContent of a tool whose Structured method returns a typed value: written by the codec the generator emits
// for that type, and absent when the method answers null. Called by generated code.
[EditorBrowsable(EditorBrowsableState.Never)]
public static class McpStructured
{
    public static string? Json<T>(T? value) where T : class => value is null ? null : JsonCodec<T>.Serialize(value);
}
