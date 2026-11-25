namespace Neemle.Api.Lite;

[System.AttributeUsage(System.AttributeTargets.Method)]
public sealed class McpDenialRowsAttribute(params string[] entityTypes) : System.Attribute
{
    public string[] EntityTypes { get; } = entityTypes;
}
