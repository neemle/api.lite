namespace Neemle.ApiLite;

public interface IMcpVisibilityHook
{
    Task<IReadOnlyCollection<string>> FilterAsync(
        McpCaller caller, IReadOnlyList<string> visible, CancellationToken cancellationToken);
}
