namespace Neemle.ApiLite.Declarations;

public enum McpAccessClass
{
    Bound,
    Resolved,
    Unscoped,
}

[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class McpAccessAttribute(McpAccessClass access) : Attribute
{
    public McpAccessClass Access { get; } = access;

    public string Model { get; set; } = "";

    public string Arg { get; set; } = "";

    public string Kind { get; set; } = "";

    public string IdArg { get; set; } = "";

    public string Reason { get; set; } = "";

    public string AbsentReason { get; set; } = "";
}
