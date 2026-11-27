namespace Neemle.ApiLite;

public enum McpTenancyClass
{
    Bound,
    Resolved,
    TenantFree,
}

[System.AttributeUsage(System.AttributeTargets.Method, AllowMultiple = true)]
public sealed class McpTenancyAttribute(McpTenancyClass tenancy) : System.Attribute
{
    public McpTenancyClass Tenancy { get; } = tenancy;

    public string Kind { get; set; } = "";
    public string IdArg { get; set; } = "";
    public string Reason { get; set; } = "";
    public string TenantArg { get; set; } = "";
    public string ScopeArg { get; set; } = "";
    public string AbsentReason { get; set; } = "";
}
