namespace Neemle.Api.Lite;

[System.AttributeUsage(System.AttributeTargets.Property, AllowMultiple = false, Inherited = false)]
public sealed class McpSchemaFragmentAttribute(string schema) : System.Attribute
{
    public string Schema { get; } = schema;
}
