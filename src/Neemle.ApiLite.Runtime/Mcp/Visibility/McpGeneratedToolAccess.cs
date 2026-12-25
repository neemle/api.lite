namespace Neemle.ApiLite;

public readonly record struct McpGeneratedToolAccess(bool Authorize, string? Permission, bool ResourceBound)
{
    // The providers the action allows ([Authorize(Scheme = ...)]), as written; null is every provider of the surface.
    public string? Schemes { get; init; }

    internal McpToolAccess Access =>
        Permission is { } name ? McpToolAccess.Permission(name)
        : Authorize ? McpToolAccess.Authenticated
        : McpToolAccess.Public;
}
