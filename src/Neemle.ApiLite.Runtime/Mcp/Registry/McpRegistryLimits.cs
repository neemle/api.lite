namespace Neemle.ApiLite;

public static class McpRegistryLimits
{
    // The most UTF-8 bytes one schema text (an argument's schema fragment or an output schema) may hold.
    public const int MaxSchemaBytes = 65536;

    // The most characters a tool name, an argument name or a permission name may hold.
    public const int MaxNameLength = 128;

    internal const int ListedSchemaMaxDepth = 61;

    internal const int ArgumentSchemaMaxDepth = 59;
}
