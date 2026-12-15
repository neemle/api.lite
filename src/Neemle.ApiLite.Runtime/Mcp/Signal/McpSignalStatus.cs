namespace Neemle.ApiLite;

public sealed class McpSignalStatus
{
    private long failed;

    internal McpSignalStatus()
    {
    }

    public long FailedCount => Interlocked.Read(ref failed);

    internal void Refused() => Interlocked.Increment(ref failed);
}
