namespace Neemle.ApiLite;

// The tenant an MCP tool's permission is asked for, read from the text of the tenant argument the tool declares.
public static class McpPermission
{
    // True when the text names no tenant (tenant is null) or a tenant id. False for any other text, and for the empty
    // id: a permission cannot be established for a tenant that is not an id, and the caller is refused instead of
    // being asked about nobody.
    public static bool TryTenantOf(string? text, out Guid? tenant)
    {
        tenant = null;
        if (string.IsNullOrEmpty(text)) return true;
        if (!Guid.TryParse(text, out var id) || id == Guid.Empty) return false;
        tenant = id;
        return true;
    }
}
