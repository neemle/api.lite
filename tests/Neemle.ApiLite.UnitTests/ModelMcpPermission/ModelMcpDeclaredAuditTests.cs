using Microsoft.CodeAnalysis;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class ModelMcpDeclaredAuditTests
{
    private static readonly Guid A = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid S = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid Item = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid P = PermissionSession.Parent;

    private static PermissionSession Start() => new(ModelMcpPermissionHosts.Shared.Value);

    private static string Row(Guid? tenant, Guid? scope, string? org, Guid entity) =>
        $"audit:{PermissionSession.Caller}:item:{entity}:write:"
        + $"t={tenant ?? Guid.Empty};s={scope ?? Guid.Empty};o={org};p=0";

    private static string[] Rows(PermissionSession session) =>
        [.. session.Entries.Where(e => e.StartsWith("audit:", StringComparison.Ordinal))];

    [Fact(DisplayName = "a refused permission files the row through the declared service, parameters bound by name: "
        + "actor, entity type, entity id, attempted and the denied model")]
    public void A_denied_permission_files_the_declared_row()
    {
        var session = Start();
        session.Denied.Add($"permission-tenant:{A}:items.write");

        var answer = session.Call("a.tenant", $"{{\"tenantId\":\"{A}\",\"item\":\"{Item}\"}}");

        Assert.Equal("Forbidden", answer.Text);
        Assert.Equal([Row(A, null, null, Item)], Rows(session));
        Assert.Equal(0, session.Ran);
    }

    [Fact(DisplayName = "the row is present when the call answers, though the audit service finishes later")]
    public void The_audit_call_is_awaited()
    {
        var session = Start();
        session.Denied.Add($"permission-tenant:{A}:items.write");

        var answer = session.Call("a.tenant", $"{{\"tenantId\":\"{A}\",\"item\":\"{Item}\"}}");

        Assert.Equal("Forbidden", answer.Text);
        Assert.Single(Rows(session));
    }

    [Fact(DisplayName = "the row of a scope carries the scope and the tenant ParentOf answered, after the permission")]
    public void The_row_of_a_chain_names_every_model_of_it()
    {
        var session = Start();
        session.Denied.Add($"permission-tenant:{P}:items.write");

        session.Call("a.scope", $"{{\"scopeId\":\"{S}\",\"item\":\"{Item}\"}}");

        Assert.Equal([Row(P, S, null, Item)], Rows(session));
        Assert.Equal($"permission-tenant:{P}:items.write", session.Entries[^2]);
    }

    [Fact(DisplayName = "the row of a refused root carries that root's chain only, and a declaration naming no entity "
        + "id files the empty id")]
    public void The_row_is_filed_for_the_denied_root()
    {
        var session = Start();
        session.Denied.Add("authorizer:items.write");

        session.Call("a.mixed", $"{{\"tenantId\":\"{A}\",\"orgId\":\"acme\"}}");

        Assert.Equal([Row(null, null, "acme", Guid.Empty)], Rows(session));
    }

    [Fact(DisplayName = "a granted permission and a refused access question file no row; an empty parent files the "
        + "library's refusal and no permission row")]
    public void Nothing_else_files_a_row()
    {
        var session = Start();
        session.Call("a.tenant", $"{{\"tenantId\":\"{A}\",\"item\":\"{Item}\"}}");
        Assert.Empty(Rows(session));

        session = Start();
        session.Denied.Add($"reach-tenant:{A}");
        session.Call("a.tenant", $"{{\"tenantId\":\"{A}\",\"item\":\"{Item}\"}}");
        Assert.Empty(Rows(session));

        session = Start();
        session.ScopeTenants[S] = Guid.Empty;
        session.Call("a.scope", $"{{\"scopeId\":\"{S}\",\"item\":\"{Item}\"}}");
        Assert.Equal([Unasked("a.scope")], Rows(session));
    }

    [Fact(DisplayName = "[SEC][APIL-137] a Resolved id that resolves to the empty id hands the library's refusal to the "
        + "declared service")]
    public void An_empty_resolved_root_is_handed_over()
    {
        var session = Start();
        session.SetLog("Resolved", Guid.Empty);

        var answer = session.Call("p.resolved", $"{{\"id\":\"{A}\"}}");

        Assert.Equal("Forbidden", answer.Text);
        Assert.Equal([Unasked("p.resolved")], Rows(session));
    }

    // The row of a refusal the library decides: the tool's name, no entity and no id of a model.
    private static string Unasked(string tool) =>
        $"audit:{PermissionSession.Caller}:mcp.tool:{Guid.Empty}:{tool}:t={Guid.Empty};s={Guid.Empty};o=;p=0";

    [Fact(DisplayName = "APILITE034: a host that declares no denial audit service cannot file the row of a tool that "
        + "asks for one")]
    public void A_host_without_an_audit_service_is_refused()
    {
        var declarations = ModelMcpPermissionHosts.Declarations.Replace(
            "[assembly: ApiLiteDenialAudit(typeof(PmAudit), nameof(PmAudit.Record))]", "", StringComparison.Ordinal);

        var built = ModelMcpRun.Compile(ModelMcpPermissionHosts.Source(declarations));

        var message = built.Diagnostics.First(d => d.Id == "APILITE034")
            .GetMessage(System.Globalization.CultureInfo.InvariantCulture);
        Assert.EndsWith("the host declares no [assembly: ApiLiteDenialAudit] service to file the row with", message);
        Assert.All(
            built.Diagnostics.Where(d => d.Id == "APILITE034"),
            d => Assert.Equal(DiagnosticSeverity.Error, d.Severity));
    }

    [Fact(DisplayName = "every tool that asks a row of a host with no audit service is reported, none is dropped")]
    public void Every_unfiled_tool_is_reported()
    {
        var declarations = ModelMcpPermissionHosts.Declarations.Replace(
            "[assembly: ApiLiteDenialAudit(typeof(PmAudit), nameof(PmAudit.Record))]", "", StringComparison.Ordinal);

        var built = ModelMcpRun.Compile(ModelMcpPermissionHosts.Source(declarations));

        Assert.Equal(3, built.Diagnostics.Count(d => d.Id == "APILITE034"));
    }
}
