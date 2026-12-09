namespace Neemle.ApiLite;

[Flags]
public enum McpEras
{
    Legacy = 1,
    Modern = 2,
    Both = Legacy | Modern,
}
