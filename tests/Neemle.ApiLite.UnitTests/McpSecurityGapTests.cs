using Microsoft.CodeAnalysis;
using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

// APIL-178 (Generator, unit stage): the refusals of the MCP security rules no matrix row reaches, and the wrapper of a
// host whose caller is not an McpCaller. Each refusal is one APILITE034 or APILITE035 error that names the rule.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpSecurityGapTests
{
    private const string Tool = """
        [McpTool("t.x", Description = "d", Mask = "m", View = typeof(ThingView), Serialized = typeof(SecJson))]
        """;

    private static Diagnostic Refused(string source) =>
        Assert.Single(Compile(source).Diagnostics, d => d.Severity == DiagnosticSeverity.Error);

    private const string BoundTenant = "[McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = \"tenantId\")]";

    private static string Denial(string attributes, string tenant = BoundTenant) =>
        DeclaredVariant($$"""
            public class T
            {
                {{attributes}}
                {{tenant}}
                {{Tool}}
                public Task<Outcome<Thing>> X(Guid tenantId) => Act.Run();
            }
            """);

    [Theory(DisplayName = "a denial declaration is refused when it is not the only one, has no permission to deny, or "
                          + "names a blank entity or operation")]
    [InlineData(
        "[RequirePermission(\"p\")] [AuditPermissionDenial(\"a\", \"b\")] [AuditPermissionDenial(\"c\", \"d\")]",
        "exactly one [AuditPermissionDenial] declaration is allowed")]
    [InlineData("[AuditPermissionDenial(\"a\", \"b\")]", "the declaration requires [RequirePermission]")]
    [InlineData("[RequirePermission(\"p\")] [AuditPermissionDenial(\"\", \"b\")]",
        "entityType and attempted must be non-blank compile-time strings")]
    [InlineData("[RequirePermission(\"p\")] [AuditPermissionDenial(\"a\", \" \")]",
        "entityType and attempted must be non-blank compile-time strings")]
    public void An_unfileable_denial_is_APILITE034(string attributes, string reason)
    {
        var error = Refused(Denial(attributes));

        Assert.Equal("APILITE034", error.Id);
        Assert.Contains(reason, error.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a permission on a tool whose scope is optional is APILITE035: the scope's tenant is asked")]
    public void A_permission_on_an_optional_scope_is_refused()
    {
        var error = Refused(DeclaredVariant($$"""
            public class T
            {
                [RequirePermission("p")]
                [McpAccess(McpAccessClass.Bound, Model = "scopeId", Arg = "scopeId", AbsentReason = "lists across scopes")]
                {{Tool}}
                public Task<Outcome<Thing>> X(Guid? scopeId) => Act.Run();
            }
            """));

        Assert.Equal("APILITE035", error.Id);
        Assert.Equal(
            "Sec.T.X ([McpTool(\"t.x\")]): a permission on a tool whose model has a parent is asked about the root "
            + "of its chain: argument 'scopeId' of model 'scopeId' must be a required argument typed as the "
            + "host declared it (System.Guid)", error.GetMessage());
    }

    private const string Permitted = """
        public class T
        {
            [RequirePermission("p")]
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
            [McpTool("t.x", Description = "d", Mask = "m", View = typeof(ThingView), Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> X(Guid tenantId) => Act.Run();
        }
        """;

    private static string Wrapped(string host) =>
        GeneratorCompileHarness.Flat(Compile(DeclaredVariant(Permitted).Replace(
            "public partial class SecMcp : McpHost;",
            "public partial class SecMcp : McpHost\n{\n" + host + "\n}", StringComparison.Ordinal)).Tools);

    [Fact(DisplayName = "a permission is asked for the user as the authenticator spelt it when the host carries the "
                        + "caller as an McpCaller, and for the Guid's own spelling when it does not")]
    public void The_user_asked_about_is_the_callers_own_spelling_when_there_is_one()
    {
        var caller = Wrapped("");
        var other = Wrapped(
            "private Task Audit(string pat, Guid tenantId, Guid scopeId, string entityType, Guid entityId, "
            + "string action) => Task.CompletedTask;");

        Assert.Contains("__pat.UserId ?? __uid.ToString()", caller, StringComparison.Ordinal);
        Assert.DoesNotContain("__pat.UserId", other, StringComparison.Ordinal);
        Assert.Contains("__user = __uid.ToString()", other, StringComparison.Ordinal);
    }
}
