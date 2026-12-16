namespace Neemle.ApiLite;

/// <summary>
/// A host decision about which tools a caller may see, registered in dependency injection (one service per
/// decision; several are applied in registration order). It is asked after the library has filtered by access, and
/// it can only take tools away: a name it returns that was not in <c>visible</c> is ignored, and a hook that throws,
/// is cancelled by something other than the request, or returns null leaves only the tools open to every caller.
/// While a hook is registered the list can differ between callers, so the modern list answers cacheScope
/// <c>private</c>. A tool the hook leaves out is refused on tools/call like a tool the caller may not see: the hook
/// is asked with the one tool name being called, so decide per name.
/// </summary>
public interface IMcpVisibilityHook
{
    /// <summary>Returns the names of <c>visible</c> the caller may keep; every other name is hidden.</summary>
    Task<IReadOnlyCollection<string>> FilterAsync(
        McpCaller caller, IReadOnlyList<string> visible, CancellationToken cancellationToken);
}
