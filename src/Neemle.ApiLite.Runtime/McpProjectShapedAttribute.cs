namespace Neemle.ApiLite;

[System.AttributeUsage(System.AttributeTargets.Property, AllowMultiple = false, Inherited = false)]
public sealed class McpProjectShapedAttribute : System.Attribute
{
    public bool AllowsStringArrayValues { get; set; }

    public bool AllowsObjectValues { get; set; }
}
