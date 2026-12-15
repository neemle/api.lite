namespace Neemle.ApiLite;

public sealed class McpSignalReceiver
{
    private readonly InMemoryMcpChangeSignal local;

    internal McpSignalReceiver(InMemoryMcpChangeSignal local) => this.local = local;

    public void Receive(McpSignalKind kind, Guid originInstanceId)
    {
        if (originInstanceId != local.InstanceId) local.Deliver(kind);
    }
}
