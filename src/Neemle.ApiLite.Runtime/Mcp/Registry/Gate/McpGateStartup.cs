namespace Neemle.ApiLite;

internal static class McpGateStartup
{
    internal static void Require(IReadOnlyList<McpToolChange?> changes, Func<bool>? authorizerRegistered)
    {
        if (authorizerRegistered is null) return;
        var asking = changes.FirstOrDefault(AsksPermission);
        if (asking is not null && !authorizerRegistered())
            throw McpToolValidation.Refused(
                asking.Name, $"asks a permission and {typeof(IAuthorizer).FullName} is not registered");
    }

    private static bool AsksPermission(McpToolChange? change) =>
        change?.Tool?.Security?.Access.Kind == McpAccessKind.Permission;
}
