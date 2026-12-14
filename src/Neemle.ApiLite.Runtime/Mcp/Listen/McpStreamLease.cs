namespace Neemle.ApiLite;

internal sealed class McpStreamLease(McpStreamBudget budget) : IDisposable
{
    private McpStreamBudget? held = budget;

    public void Dispose() => Interlocked.Exchange(ref held, null)?.Release();
}
