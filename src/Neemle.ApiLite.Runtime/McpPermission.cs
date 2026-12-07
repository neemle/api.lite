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

    // The permission asked for every tenant the tool names: each scope's tenant and each tenant argument, all of which
    // must hold. An equal tenant is asked once; when none is a tenant the permission is asked once with no tenant, as
    // REST asks it of a route without one. An empty tenant id refuses the call before anything is asked.
    public static async Task<McpPermissionAnswer> AskAsync(
        IAuthorizer authorizer, string user, string permission, Guid?[] candidates)
    {
        ArgumentNullException.ThrowIfNull(authorizer);
        ArgumentNullException.ThrowIfNull(candidates);
        if (candidates.Any(x => x == Guid.Empty)) return new McpPermissionAnswer(false, null);
        var tenants = candidates.Where(x => x is not null).Distinct().ToList();
        if (tenants.Count == 0) tenants.Add(null);
        foreach (var tenant in tenants)
            if (!await authorizer.HasPermissionAsync(user, permission, tenant).ConfigureAwait(false))
                return new McpPermissionAnswer(false, tenant);
        return new McpPermissionAnswer(true, null);
    }
}
