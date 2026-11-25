namespace Neemle.Api.Lite;

[System.AttributeUsage(System.AttributeTargets.Method)]
public sealed class McpToolAttribute(string tool) : System.Attribute
{
    public string Tool { get; } = tool;

    public string Description { get; set; } = "";

    public string Mask { get; set; } = "";
    public string EntryMask { get; set; } = "";
    public string[] PublishedRefusals { get; set; } = [];
    public string AuditDenial { get; set; } = "";
    public string DenialTenant { get; set; } = "";
    public string[] DenialFacts { get; set; } = [];
    public System.Type? View { get; set; }
    public System.Type? Serialized { get; set; }
    public string Render { get; set; } = "Render";
    public string Structured { get; set; } = "";
    public string StampFrom { get; set; } = "";
    public string Audit { get; set; } = "";
    public string[] Arguments { get; set; } = [];
    public string[] AliasHints { get; set; } = [];
    public string[] Required { get; set; } = [];
    public string[] RequiredGroups { get; set; } = [];
    public string[] Malformed { get; set; } = [];
}
