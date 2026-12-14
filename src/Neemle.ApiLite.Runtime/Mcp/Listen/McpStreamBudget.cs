namespace Neemle.ApiLite;

internal sealed class McpStreamBudget(int capacity, Action? beforeTake = null)
{
    private int taken;

    internal int Taken => Volatile.Read(ref taken);

    internal McpStreamLease? TryAcquire(string principalKey)
    {
        while (true)
        {
            var current = Volatile.Read(ref taken);
            if (current >= capacity) return null;
            beforeTake?.Invoke();
            if (Interlocked.CompareExchange(ref taken, current + 1, current) == current)
                return new McpStreamLease(this);
        }
    }

    internal void Release() => Interlocked.Decrement(ref taken);
}
