using Microsoft.Extensions.Primitives;

namespace Neemle.ApiLite;

// What a protocol hands the operation call: REST's own request, texts and bytes only, so that REST's parsers and codec
// read it. Values holds each route and query parameter the caller sent, by name, with every text sent for it; a
// parameter that was not sent has no entry. The transcoder chooses how the dictionary compares names (REST's query
// lookup ignores case). Body is the request body as UTF-8 JSON, null when there is none.
public sealed class OperationRequest(IReadOnlyDictionary<string, StringValues> values, byte[]? body)
{
    public IReadOnlyDictionary<string, StringValues> Values { get; } = values;

    public byte[]? Body { get; } = body;
}
