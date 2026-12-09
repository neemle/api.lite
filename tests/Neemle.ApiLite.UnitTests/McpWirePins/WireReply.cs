using System.Text;

namespace Neemle.ApiLite.Tests;

public sealed record WireReply(int Status, string ContentType, IReadOnlyList<string> Headers, string Body)
{
    private static readonly string[] VolatileHeaders = ["Date"];

    public static async Task<WireReply> ReadAsync(HttpResponseMessage response)
    {
        var bytes = await response.Content.ReadAsByteArrayAsync();
        var headers = response.Headers.Concat(response.Content.Headers)
            .Where(header => !VolatileHeaders.Contains(header.Key, StringComparer.OrdinalIgnoreCase))
            .Select(header => $"{header.Key}: {string.Join(", ", header.Value)}")
            .Order(StringComparer.Ordinal)
            .ToArray();
        var contentType = response.Content.Headers.ContentType?.ToString() ?? "";
        return new WireReply((int)response.StatusCode, contentType, headers, Encoding.UTF8.GetString(bytes));
    }
}
