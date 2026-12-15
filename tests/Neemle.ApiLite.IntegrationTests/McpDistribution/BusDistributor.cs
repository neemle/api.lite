namespace Neemle.ApiLite.Tests;

internal sealed class BusDistributor : IMcpSignalDistributor
{
    private readonly SharedBus bus;

    public BusDistributor(SharedBus bus, McpSignalReceiver receiver)
    {
        this.bus = bus;
        bus.Subscribe(receiver.Receive);
    }

    public void PublishRemote(McpSignalKind kind, Guid originInstanceId) => bus.Publish(kind, originInstanceId);
}
