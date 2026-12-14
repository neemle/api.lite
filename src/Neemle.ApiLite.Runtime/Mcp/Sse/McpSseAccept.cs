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
        && (NameValueHeaderValue.Find(range.Parameters, "q") is not { } q
            || IsQValue(q.Value.AsSpan()) && range.Quality > 0);

    private static bool IsQValue(ReadOnlySpan<char> text) => text switch
    {
        ['0' or '1'] => true,
        ['0', '.', .. var decimals] => decimals.Length <= 3 && decimals.IndexOfAnyExceptInRange('0', '9') < 0,
        ['1', '.', .. var zeros] => zeros.Length <= 3 && zeros.IndexOfAnyExcept('0') < 0,
        _ => false,
    };
}
