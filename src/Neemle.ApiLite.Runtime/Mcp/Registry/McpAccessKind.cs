namespace Neemle.ApiLite;

// How a runtime MCP tool is reached. Unset is the zero value on purpose: an access that was never declared is not a
// kind the registry accepts, so forgetting it can never read as Public.
public enum McpAccessKind
{
    Unset = 0,
    Public = 1,
    Authenticated = 2,
    Permission = 3,
}
