namespace Neemle.ApiLite.Tests;

internal sealed class ReceivingDistributor(McpSignalReceiver receiver, TaskCompletionSource<McpSignalReceiver> told)
    : IMcpSignalDistributor
{
    public void PublishRemote(McpSignalKind kind, Guid originInstanceId) => told.TrySetResult(receiver);
}
