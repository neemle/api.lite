using System.Text;

namespace Neemle.ApiLite.Tests;

internal sealed class McpListenHttpStream(HttpResponseMessage response, StreamReader reader) : IDisposable
{
    internal HttpResponseMessage Response => response;

    internal McpListenSubscription Subscription { get; set; } = null!;

    internal async Task<string?> NextAsync()
    {
        using var detector = new CancellationTokenSource(McpListenRig.Detector);
        var frame = new StringBuilder();
        while (await reader.ReadLineAsync(detector.Token) is { } line)
        {
            frame.Append(line).Append('\n');
            if (line.Length == 0) return frame.ToString();
        }

        return null;
    }

    internal async Task<string?> LineAsync()
    {
        using var detector = new CancellationTokenSource(McpListenRig.Detector);
        return await reader.ReadLineAsync(detector.Token);
    }

    internal async Task<long> DrainAsync()
    {
        using var detector = new CancellationTokenSource(McpListenRig.Detector);
        var buffer = new char[81920];
        long total = 0;
        try
        {
            while (await reader.ReadAsync(buffer, detector.Token) is > 0 and var read) total += read;
        }
        catch (IOException)
        {
        }

        return total;
    }

    public void Dispose()
    {
        reader.Dispose();
        response.Dispose();
    }
}
