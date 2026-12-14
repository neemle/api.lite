using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

namespace Neemle.ApiLite;

internal static class McpSseAccept
{
    private static readonly string[] Ranges = [McpSseWriter.ContentType, "text/*", "*/*"];

    internal static bool Allows(StringValues accept) =>
        MediaTypeHeaderValue.TryParseList(accept, out var ranges) && ranges.Any(Admits);

    private static bool Admits(MediaTypeHeaderValue range) =>
        Ranges.Any(match => range.MediaType.Equals(match, StringComparison.OrdinalIgnoreCase))
        && (NameValueHeaderValue.Find(range.Parameters, "q") is null || range.Quality > 0);
}
