namespace Neemle.ApiLite;

public interface IMcpSignalDistributor
{
    void PublishRemote(McpSignalKind kind, Guid originInstanceId);
}
