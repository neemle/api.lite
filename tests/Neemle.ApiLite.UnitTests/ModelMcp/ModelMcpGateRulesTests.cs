using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class ModelMcpGateRulesTests
{
    private const string Where = "Mm.T.X ([McpTool(\"t.x\")]): ";

    private const string Tenant = "[McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = \"id\")]";

    private static string Tool(string attributes, string parameters = "Guid id") =>
        "[Authorize]\npublic class T\n{\n" + attributes + "\n[McpTool(\"t.x\", Description = \"d\", Mask = \"Masked\", "
        + ModelMcpRun.Tool + ")]\npublic Task<Outcome<Thing>> X(" + parameters + ") => Act.Run();\n}\n";

    private const string RoleGates = """
        [assembly: ApiLiteGate(typeof(Neemle.ApiLite.RequireTenantOwnerAttribute), Model = "tenantId",
            Method = nameof(MmAccess.TenantOwner))]
        [assembly: ApiLiteGate(typeof(Neemle.ApiLite.RequireTenantMemberAttribute), Model = "tenantId",
            Method = nameof(MmAccess.TenantOwner))]

        """;

    private static ModelMcpRun.Built Compile(string attributes, string parameters = "Guid id") =>
        ModelMcpRun.Compile(ModelMcpHosts.Source(Tool(attributes, parameters)));

    [Theory(DisplayName = "APILITE035: a gate that cannot be asked as REST asks it is refused, naming the reason, in "
        + "neutral words")]
    [InlineData("[MmEdit]" + Tenant, "Guid id",
        "the gate of model 'projectId' has no id to ask about: the tool declares no required argument of that "
        + "model, typed as the host declared it")]
    [InlineData("[MmOwner]" + Tenant, "string id",
        "argument 'id' of model 'tenantId' must be a required argument typed as the host declared it (System.Guid)")]
    [InlineData("[MmOwner][McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = \"id\", AbsentReason = \"x\")]",
        "Guid? id",
        "argument 'id' of model 'tenantId' must be a required argument typed as the host declared it (System.Guid)")]
    [InlineData("[MmEdit][McpAccess(McpAccessClass.Bound, Model = \"projectId\", Arg = \"id\")]", "string id",
        "argument 'id' of model 'projectId' must be a required argument typed as the host declared it (int)")]
    [InlineData(
        "[RequirePermission(\"p\")][McpAccess(McpAccessClass.Bound, Model = \"scopeId\", Arg = \"id\", "
        + "AbsentReason = \"x\")]",
        "Guid? id",
        "a permission on a tool whose model has a parent is asked about the root of its chain: argument 'id' of model "
        + "'scopeId' must be a required argument typed as the host declared it (System.Guid)")]
    public void A_gate_that_cannot_be_asked_is_refused(string attributes, string parameters, string reason)
    {
        var built = Compile(attributes, parameters);

        Assert.Equal(Where + reason, ModelMcpRun.Message(built, "APILITE035"));
        Assert.DoesNotContain("t.x", built.Tools, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a gate of a model the tool does not name is refused even when the tool names a descendant "
        + "of it")]
    public void A_gate_of_a_model_the_tool_does_not_name_is_refused_beside_a_descendant()
    {
        var built = Compile(
            "[MmEdit][McpAccess(McpAccessClass.Bound, Model = \"jobId\", Arg = \"id\")]", "string id");

        Assert.Equal(
            Where + "the gate of model 'projectId' has no id to ask about: the tool declares no required argument of "
            + "that model, typed as the host declared it",
            ModelMcpRun.Message(built, "APILITE035"));
    }

    [Theory(DisplayName = "APILITE034: a denial row needs a required argument of a declared model whose chain ends "
        + "at a Guid")]
    [InlineData("[McpAccess(McpAccessClass.Unscoped, Reason = \"x\")]", "Guid id")]
    [InlineData("[McpAccess(McpAccessClass.Bound, Model = \"orgId\", Arg = \"id\")]", "string id")]
    [InlineData("[McpAccess(McpAccessClass.Bound, Model = \"jobId\", Arg = \"id\")]", "string id")]
    [InlineData("[McpAccess(McpAccessClass.Bound, Model = \"projectId\", Arg = \"id\")]", "int id")]
    [InlineData(
        "[McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = \"id\", AbsentReason = \"x\")]",
        "Guid? id")]
    public void A_denial_row_needs_a_model_to_file_against(string access, string parameters)
    {
        var built = Compile(
            "[RequirePermission(\"p\")][AuditPermissionDenial(\"item\", \"write\")]" + access, parameters);

        Assert.Equal(
            Where + "the declaration needs a model to file the row against, and the tool declares no required argument "
            + "of a declared model whose chain ends at a Guid id, typed as the host declared it",
            ModelMcpRun.Message(built, "APILITE034"));
    }

    [Fact(DisplayName = "a denial row of a tool that names a required Guid model is filed against the tenant the "
        + "permission refused")]
    public void A_denial_row_is_filed_against_the_root()
    {
        var built = Compile("[RequirePermission(\"p\")][AuditPermissionDenial(\"item\", \"write\")]" + Tenant);

        Assert.DoesNotContain(built.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains("RecordAsync", ModelMcpRun.Wrapper(built, "t.x"), StringComparison.Ordinal);
    }

    [Theory(DisplayName = "APILITE021 counts every gate use of an [McpTool]: two host gates, a host gate and a role "
        + "attribute beside it")]
    [InlineData("[MmOwner][MmKeyed(\"k\")]")]
    [InlineData("[MmOwner][RequireTenantMember]")]
    [InlineData("[RequireTenantOwner][RequireTenantMember]")]
    public void More_than_one_gate_is_refused(string gates)
    {
        var built = ModelMcpRun.Compile(ModelMcpRun.Source(
            Tool(gates + Tenant), ModelMcpHosts.Models + RoleGates, ModelMcpHosts.Types));

        Assert.StartsWith(
            "Action 'Mm.T.X ([McpTool(\"t.x\")])' (route 'MCP') carries more than one gate attribute.",
            ModelMcpRun.Message(built, "APILITE021"), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a required argument typed as the host declared it is accepted with a gate")]
    public void The_gated_forms_are_accepted()
    {
        var built = Compile("[MmOwner]" + Tenant);
        Assert.DoesNotContain(built.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains("TenantOwner", ModelMcpRun.Wrapper(built, "t.x"), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an id the host resolves is typed as the host declared it, so a gate on its model is accepted")]
    public void A_resolved_id_may_be_gated()
    {
        var built = Compile(
            "[MmOwner][McpAccess(McpAccessClass.Resolved, Model = \"tenantId\", Kind = ResolvableKinds.Parcel, "
            + "IdArg = \"id\")]");

        Assert.DoesNotContain(built.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains("TenantOwner", ModelMcpRun.Wrapper(built, "t.x"), StringComparison.Ordinal);
    }
}
