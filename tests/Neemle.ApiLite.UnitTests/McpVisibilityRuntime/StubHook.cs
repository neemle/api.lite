namespace Neemle.ApiLite.Tests;

internal sealed class StubHook(
    Func<McpCaller, IReadOnlyList<string>, CancellationToken, Task<IReadOnlyCollection<string>>> filter)
    : IMcpVisibilityHook
{
    private readonly List<string[]> shown = [];

    internal string[][] Shown
    {
        get
        {
            lock (shown) return [.. shown];
        }
    }

    internal static StubHook Removing(params string[] names) =>
        new((_, visible, _) => Task.FromResult<IReadOnlyCollection<string>>([.. visible.Except(names)]));

    internal static StubHook Adding(params string[] names) =>
        new((_, visible, _) => Task.FromResult<IReadOnlyCollection<string>>([.. visible, .. names]));

    internal static StubHook Keeping(Func<McpCaller, string, bool> keep) =>
        new((caller, visible, _) => Task.FromResult<IReadOnlyCollection<string>>(
            [.. visible.Where(name => keep(caller, name))]));

    internal static StubHook Throwing(Exception failure) => new((_, _, _) => throw failure);

    internal static StubHook Returning(IReadOnlyCollection<string>? names) =>
        new((_, _, _) => Task.FromResult(names!));

    public Task<IReadOnlyCollection<string>> FilterAsync(
        McpCaller caller, IReadOnlyList<string> visible, CancellationToken cancellationToken)
    {
        lock (shown) shown.Add([.. visible]);
        return filter(caller, visible, cancellationToken);
    }
}
