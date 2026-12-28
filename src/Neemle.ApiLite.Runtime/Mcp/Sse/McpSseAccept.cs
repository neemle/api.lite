using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

namespace Neemle.ApiLite;

internal static class McpSseAccept
{
    // The ranges that match text/event-stream, the most specific first.
    private static readonly string[] Ranges = [McpSseWriter.ContentType, "text/*", "*/*"];

    // The most specific of the ranges that name the stream decide (RFC 9110 12.5.1): by the type first, then by a media
    // parameter. One of those has to admit.
    internal static bool Allows(StringValues accept) =>
        MediaTypeHeaderValue.TryParseList(accept, out var ranges)
        && Ranges.Select(level => Named(ranges, level)).FirstOrDefault(named => named.Length > 0)?.Any(Admits) == true;

    // Of one type, a range that states the stream's charset is more specific than one that states none.
    private static MediaTypeHeaderValue[] Named(IList<MediaTypeHeaderValue> ranges, string level)
    {
        MediaTypeHeaderValue[] named =
        [
            .. ranges.Where(range =>
                range.MediaType.Equals(level, StringComparison.OrdinalIgnoreCase) && range.Parameters.All(Matches)),
        ];
        MediaTypeHeaderValue[] stated = [.. named.Where(range => range.Parameters.Any(IsCharset))];
        return stated.Length > 0 ? stated : named;
    }

    // The stream is UTF-8 and has no other media parameter, so a range that asks for anything else does not name it.
    // q is the weight, not a media parameter. A quoted value is read as what it quotes.
    private static bool Matches(NameValueHeaderValue parameter) =>
        parameter.Name.Equals("q", StringComparison.OrdinalIgnoreCase)
        || IsCharset(parameter) && HeaderUtilities.UnescapeAsQuotedString(parameter.Value)
            .Equals("utf-8", StringComparison.OrdinalIgnoreCase);

    private static bool IsCharset(NameValueHeaderValue parameter) =>
        parameter.Name.Equals("charset", StringComparison.OrdinalIgnoreCase);

    private static bool Admits(MediaTypeHeaderValue range) =>
        NameValueHeaderValue.Find(range.Parameters, "q") is not { } q
        || IsQValue(q.Value.AsSpan()) && range.Quality > 0;

    private static bool IsQValue(ReadOnlySpan<char> text) => text switch
    {
        ['0' or '1'] => true,
        ['0', '.', .. var decimals] => decimals.Length <= 3 && decimals.IndexOfAnyExceptInRange('0', '9') < 0,
        ['1', '.', .. var zeros] => zeros.Length <= 3 && zeros.IndexOfAnyExcept('0') < 0,
        _ => false,
    };
}
