namespace Neemle.ApiLite;

// What a caller must be to use a runtime tool: anyone, a signed-in caller, or a caller holding one named permission.
// default(McpToolAccess) is Unset and is refused at registration (there is no open default).
public readonly record struct McpToolAccess(McpAccessKind Kind, string? PermissionName = null)
{
    public static McpToolAccess Public => new(McpAccessKind.Public);

    public static McpToolAccess Authenticated => new(McpAccessKind.Authenticated);

    public static McpToolAccess Permission(string name) => new(McpAccessKind.Permission, name);
}
