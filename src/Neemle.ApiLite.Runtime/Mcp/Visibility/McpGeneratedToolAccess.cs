namespace Neemle.ApiLite;

public readonly record struct McpGeneratedToolAccess(bool Authorize, string? Permission, bool ResourceBound)
{
    internal McpToolAccess Access =>
        Permission is { } name ? McpToolAccess.Permission(name)
        : Authorize ? McpToolAccess.Authenticated
        : McpToolAccess.Public;
}
