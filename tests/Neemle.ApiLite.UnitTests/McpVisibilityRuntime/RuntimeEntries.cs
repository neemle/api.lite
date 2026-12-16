namespace Neemle.ApiLite.Tests;

internal static class RuntimeEntries
{
    internal const string Open = "rt.open";

    internal const string Signed = "rt.signed";

    internal const string Guarded = "rt.guarded";

    internal const string Gated = "rt.gated";

    internal const string GatedGuarded = "rt.gatedguarded";

    internal static McpRuntimeTool With(
        string name, McpToolAccess access, Func<McpToolInvocation, Task<bool>>? gate = null) =>
        new(
            new McpToolSpec(name, "runtime " + name, [new McpToolArgumentSpec("text", "string", true, null)]),
            null, new McpToolSecurity(access, gate), McpGateRig.Ran);

    internal static McpRuntimeTool[] All() =>
    [
        With(Open, McpToolAccess.Public),
        With(Signed, McpToolAccess.Authenticated),
        With(Guarded, McpToolAccess.Permission(VisibilityHost.Needed)),
        With(Gated, McpToolAccess.Public, _ => Task.FromResult(true)),
        With(GatedGuarded, McpToolAccess.Permission(VisibilityHost.Needed), _ => Task.FromResult(true)),
    ];

    internal static void AddAll(IMcpToolRegistry registry)
    {
        foreach (var entry in All()) registry.Add(entry);
    }
}
