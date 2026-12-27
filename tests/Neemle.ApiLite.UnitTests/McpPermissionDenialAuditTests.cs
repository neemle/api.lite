using Microsoft.CodeAnalysis;
using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityFixtures;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

// APIL-27: [AuditPermissionDenial] on an [McpTool] files the row REST files; a declaration that cannot be filed is an
// error. Over the declared form (APIL-198): the row is filed through the declared denial audit service, against the
// root of the chain of the model the permission was refused for.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpPermissionDenialAuditTests
{
    private static readonly Guid User = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Tenant = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid Item = Guid.Parse("44444444-4444-4444-4444-444444444444");

    private static string Args => $$"""{"tenantId":"{{Tenant}}","itemId":"{{Item}}"}""";

    private static void Denying()
    {
        Reset();
        Decide = (_, _, _) => false;
    }

    [Fact(DisplayName = "[SEC][APIL-27] a denial on a tool that declares [AuditPermissionDenial] files the "
        + "REST row: actor, tenant, entity type, entity id from the named argument, attempted operation")]
    public void A_declared_denial_files_the_row()
    {
        Denying();
        var answer = CallOn(DeclaredFixture, "tenant.denied", Args, User.ToString());

        Assert.Equal("Forbidden", answer.Text);
        var row = Assert.Single(Denials);
        Assert.Equal(new PermissionDenialAudit(User, Tenant, null, "item", Item, "write"), row);
        Assert.Equal(0, McpSecurityFixtures.Ran);
        Assert.Equal(["access", "stage", "permission"], Order);
    }

    [Fact(DisplayName = "[SEC][APIL-27] a declaration naming no entity id argument files Guid.Empty, as REST does")]
    public void No_entity_argument_files_the_empty_id()
    {
        Denying();
        CallOn(DeclaredFixture, "tenant.noentity", $$"""{"tenantId":"{{Tenant}}"}""", User.ToString());

        Assert.Equal(Guid.Empty, Assert.Single(Denials).EntityId);
    }

    [Fact(DisplayName = "[SEC][APIL-27] a granted permission and an undeclared tool file nothing, and an "
        + "unauthenticated call files the library's own refusal alone (APIL-137)")]
    public void Nothing_else_files_a_row()
    {
        Reset();
        var granted = CallOn(DeclaredFixture, "tenant.denied", Args, User.ToString());
        Assert.False(granted.IsError, granted.Wire);
        Assert.Equal([$"{User}|items.write|{Tenant}"], Asked);

        Decide = (_, _, _) => false;
        var undeclared = CallOn(DeclaredFixture, "tenant.perm", $$"""{"tenantId":"{{Tenant}}"}""", User.ToString());
        Assert.Equal("Forbidden", undeclared.Text);
        Assert.Equal(2, Asked.Count);

        var anonymous = CallOn(DeclaredFixture, "tenant.denied", Args, null);
        Assert.Equal("Unauthorized", anonymous.Text);
        Assert.Equal(2, Asked.Count);

        Assert.Equal(
            new PermissionDenialAudit(Guid.Empty, Guid.Empty, null, "mcp.tool", Guid.Empty, "tenant.denied"),
            Assert.Single(Denials));
    }

    private static Diagnostic Reported(string tools)
    {
        var built = Compile(DeclaredVariant(tools));
        return Assert.Single(built.Diagnostics, d => d.Id == "APILITE034");
    }

    [Fact(DisplayName = "[SEC][APIL-27] a declaration on a tool with no tenant argument is APILITE034, "
        + "naming the tool")]
    public void A_tool_without_a_tenant_cannot_file_a_row()
    {
        var diagnostic = Reported("""
            public class T
            {
                [RequirePermission("p")]
                [AuditPermissionDenial("item", "write")]
                [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
                [McpTool("t.free", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Free() => Act.Run();
            }
            """);

        Assert.Equal(
            "Sec.T.Free ([McpTool(\"t.free\")]): the declaration needs a model to file the row against, and the tool "
            + "declares no required argument of a declared model whose chain ends at a Guid id, typed as the host "
            + "declared it", diagnostic.GetMessage());
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
    }

    [Fact(DisplayName = "[SEC][APIL-27] an EntityIdRouteParameter that names no bound Guid argument is "
        + "APILITE034, naming it")]
    public void An_unbindable_entity_id_is_reported()
    {
        var diagnostic = Reported("""
            public class T
            {
                [RequirePermission("p")]
                [AuditPermissionDenial("item", "write", EntityIdRouteParameter = "ghost")]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("t.ghost", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Ghost(Guid tenantId) => Act.Run();
            }
            """);

        Assert.Contains("ghost", diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("t.ghost", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][APIL-27][QA-R1] an EntityIdRouteParameter that names a text argument, or an optional "
        + "Guid argument, is APILITE034: the row's entity id is a required Guid")]
    public void An_entity_id_that_is_not_a_required_guid_is_reported()
    {
        var text = Reported("""
            public class T
            {
                [RequirePermission("p")]
                [AuditPermissionDenial("item", "write", EntityIdRouteParameter = "label")]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("t.label", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Label(Guid tenantId, string label) => Act.Run();
            }
            """);
        var optional = Reported("""
            public class T
            {
                [RequirePermission("p")]
                [AuditPermissionDenial("item", "write", EntityIdRouteParameter = "thingId")]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("t.opt", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Opt(Guid tenantId, Guid? thingId = null) => Act.Run();
            }
            """);

        Assert.Contains("'label' must name a required Guid", text.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("'thingId' must name a required Guid", optional.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][APIL-27] a tenant argument that is not a Guid cannot carry a denial row: APILITE034")]
    public void A_text_tenant_is_reported()
    {
        var diagnostic = Reported("""
            public class T
            {
                [RequirePermission("p")]
                [AuditPermissionDenial("item", "write")]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("t.text", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Text(string tenantId) => Act.Run();
            }
            """);

        Assert.Equal(
            "Sec.T.Text ([McpTool(\"t.text\")]): the declaration needs a model to file the row against, and the tool "
            + "declares no required argument of a declared model whose chain ends at a Guid id, typed as the host "
            + "declared it", diagnostic.GetMessage());
    }

    [Fact(DisplayName = "[SEC][APIL-27] a declaration without [RequirePermission], and a second declaration, "
        + "are APILITE034")]
    public void An_invalid_declaration_is_reported()
    {
        var without = Reported("""
            public class T
            {
                [AuditPermissionDenial("item", "write")]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("t.none", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> None(Guid tenantId) => Act.Run();
            }
            """);
        var twice = Reported("""
            public class T
            {
                [RequirePermission("p")]
                [AuditPermissionDenial("item", "write")]
                [AuditPermissionDenial("item", "read")]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("t.twice", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Twice(Guid tenantId) => Act.Run();
            }
            """);

        Assert.Contains("[RequirePermission]", without.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("exactly one", twice.GetMessage(), StringComparison.Ordinal);
    }
}
