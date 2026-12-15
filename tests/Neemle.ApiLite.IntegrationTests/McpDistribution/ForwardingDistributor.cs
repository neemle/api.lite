namespace Neemle.ApiLite.Tests;

internal sealed class ForwardingDistributor(Func<McpSignalReceiver> peer) : IMcpSignalDistributor
{
    public void PublishRemote(McpSignalKind kind, Guid originInstanceId) => peer().Receive(kind, originInstanceId);
}
