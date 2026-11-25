namespace Neemle.Api.Lite;

public enum McpAccountScopeClass
{
    Bound,
    Resolved,
    AccountFree,
}

[System.AttributeUsage(System.AttributeTargets.Method, AllowMultiple = true)]
public sealed class McpAccountScopeAttribute(McpAccountScopeClass scope) : System.Attribute
{
    public McpAccountScopeClass Scope { get; } = scope;

    public string Kind { get; set; } = "";
    public string IdArg { get; set; } = "";
    public string Reason { get; set; } = "";
    public string TenantArg { get; set; } = "";
    public string ProjectArg { get; set; } = "";
    public string AbsentReason { get; set; } = "";
}
