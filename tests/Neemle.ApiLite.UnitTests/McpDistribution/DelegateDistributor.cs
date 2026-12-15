namespace Neemle.ApiLite.Tests;

internal sealed class DelegateDistributor(Action<McpSignalKind, Guid> publish) : IMcpSignalDistributor
{
    public void PublishRemote(McpSignalKind kind, Guid originInstanceId) => publish(kind, originInstanceId);
}
