namespace Neemle.Api.Lite;

[System.AttributeUsage(
    System.AttributeTargets.Property | System.AttributeTargets.Class,
    AllowMultiple = false, Inherited = false)]
public sealed class McpSchemaProseAttribute(string description) : System.Attribute
{
    public string Description { get; } = description;
}
