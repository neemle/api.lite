namespace Neemle.Api.Lite;

[System.AttributeUsage(System.AttributeTargets.Property, AllowMultiple = false, Inherited = false)]
public sealed class McpSchemaConstAttribute(object value) : System.Attribute
{
    public object Value { get; } = value;
}
