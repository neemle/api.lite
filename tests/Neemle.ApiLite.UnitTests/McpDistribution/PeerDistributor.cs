using System.Threading.Channels;

namespace Neemle.ApiLite.Tests;

internal sealed class PeerDistributor(params Func<McpSignalReceiver>[] peers) : IMcpSignalDistributor
{
    private const int LoopBound = 8;

    private readonly Channel<McpSignalKind> sent = Channel.CreateUnbounded<McpSignalKind>();

    private int calls;

    internal Func<McpSignalReceiver>[] Peers { get; set; } = peers;

    public void PublishRemote(McpSignalKind kind, Guid originInstanceId)
    {
        if (Interlocked.Increment(ref calls) <= LoopBound)
            foreach (var peer in Peers) peer().Receive(kind, originInstanceId);
        sent.Writer.TryWrite(kind);
    }

    internal async Task<McpSignalKind> NextSentAsync()
    {
        using var detector = new CancellationTokenSource(DistributionInstance.Detector);
        return await sent.Reader.ReadAsync(detector.Token);
    }

    internal async Task<List<McpSignalKind>> SentUntilMarkerAsync()
    {
        var kinds = new List<McpSignalKind>();
        while (await NextSentAsync() is var kind && kind != DistributionInstance.Marker) kinds.Add(kind);
        return kinds;
    }
}
