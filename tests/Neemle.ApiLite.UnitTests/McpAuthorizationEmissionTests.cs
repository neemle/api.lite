using System.Text.RegularExpressions;
using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

// APIL-27: what the generated wrapper contains, and in which order.
[Trait("Layer", "Unit")]
public sealed class McpAuthorizationEmissionTests
{
    private static readonly Regex AuthStatement = new(
        @"if \(__uid == [^{)]*Guid\.Empty\) \{ return [^;]*""Unauthorized""[^;]*; \}\s?",
        RegexOptions.CultureInvariant);

    private static string Wrapper(string method) => McpSecurityHarness.Wrapper(DeclaredPlainFixture.Tools, method);

    [Fact(DisplayName = "[SEC][APIL-27] a public tool's wrapper has no authentication refusal, no authorizer "
        + "lookup and no permission question")]
    public void A_public_wrapper_carries_no_security_statement()
    {
        var wrapper = Wrapper("OpenPingTool");

        string[] absent =
            ["Unauthorized", "\"Forbidden\"", "IAuthorizer", "HasPermissionAsync", "McpPermission", "__authorizer"];
        foreach (var text in absent)
            Assert.DoesNotContain(text, wrapper, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][APIL-27] every wrapper, public or private, asks the admission stage exactly once")]
    public void Every_wrapper_runs_the_stage_once()
    {
        foreach (var method in new[] { "OpenPingTool", "MixedAuthTool", "MixedPermTool", "TenantPermTool" })
            Assert.Equal(1, Regex.Count(Wrapper(method), @"\.AdmitAsync\("));
    }

    [Fact(DisplayName = "[SEC][APIL-27] a private wrapper is the public wrapper of the same shape plus the "
        + "one authentication refusal")]
    public void A_private_wrapper_adds_only_the_authentication_refusal()
    {
        var publicWrapper = Wrapper("MixedPublicTool")
            .Replace("MixedPublicTool", "MixedAuthTool", StringComparison.Ordinal)
            .Replace(".Public()", ".Auth()", StringComparison.Ordinal);
        var privateWrapper = Wrapper("MixedAuthTool");

        Assert.Matches(AuthStatement, privateWrapper);
        Assert.Equal(publicWrapper, AuthStatement.Replace(privateWrapper, ""));
    }

    [Fact(DisplayName = "[SEC][APIL-27] the statements of a tenant-bound permission tool are in the order "
        + "authentication, model access, stage, permission, action")]
    public void The_statements_are_in_the_stated_order()
    {
        var wrapper = Wrapper("TenantPermTool");
        var positions = new[]
        {
            wrapper.IndexOf("Guid.Empty", StringComparison.Ordinal),
            wrapper.IndexOf(".CanAccessTenant(", StringComparison.Ordinal),
            wrapper.IndexOf(".AdmitAsync(", StringComparison.Ordinal),
            wrapper.IndexOf(".HasPermissionAsync(", StringComparison.Ordinal),
            wrapper.IndexOf("var __outcome", StringComparison.Ordinal),
        };

        Assert.All(positions, p => Assert.True(p >= 0, wrapper));
        Assert.Equal(positions.Order(), positions);
    }

    [Fact(DisplayName = "[SEC][APIL-27][F07] the authentication refusal is the first statement of the "
        + "wrapper, before any argument binding")]
    public void Authentication_is_the_first_statement()
    {
        var wrapper = Wrapper("TenantPermTool");
        var body = wrapper[(wrapper.IndexOf('{', StringComparison.Ordinal) + 1)..].TrimStart();

        Assert.StartsWith("if (__uid ==", body, StringComparison.Ordinal);
        Assert.True(wrapper.IndexOf("Guid.Empty", StringComparison.Ordinal)
            < wrapper.IndexOf("Args.", StringComparison.Ordinal), wrapper);
    }

    [Fact(DisplayName = "[SEC][APIL-27][F17] the stage is resolved first and the HTTP context only inside "
        + "the branch that has a stage")]
    public void The_context_is_looked_up_only_when_a_stage_exists()
    {
        var wrapper = Wrapper("OpenPingTool");
        var stage = wrapper.IndexOf("GetService<", StringComparison.Ordinal);
        var guard = wrapper.IndexOf("__stage is not null", StringComparison.Ordinal);
        var context = wrapper.IndexOf("ContextOf(", StringComparison.Ordinal);

        Assert.True(stage >= 0 && stage < guard && guard < context, wrapper);
    }

    [Fact(DisplayName = "[SEC][APIL-27][F18] each asked tenant is a block of its own: the user text is built from the "
        + "pattern's user id and the second question is skipped for a repeated tenant")]
    public void The_user_text_is_built_per_asked_tenant()
    {
        var wrapper = Wrapper("TenantTwoTool");

        // The declared form asks one question per tenant, each in its own block with the user text of the caller.
        Assert.Equal(2, Regex.Count(wrapper, @"var __user = __pat\.UserId \?\? __uid\.ToString\(\);"));
        Assert.Equal(2, Regex.Count(wrapper, @"__authorizer\.HasPermissionAsync\(__user, ""items\.write""\)"));
        Assert.Matches(@"__m1 != __m0", wrapper);
        Assert.Equal(2, Regex.Count(wrapper, @"\.CanAccessTenant\("));
    }

    [Fact(DisplayName = "[SEC][APIL-27] the permission question carries the user as text and the permission literal, "
        + "and the access question the parsed tenant argument")]
    public void The_permission_question_is_stated()
    {
        var wrapper = Wrapper("TenantPermTool");

        Assert.Matches(@"__authorizer\.HasPermissionAsync\(__user, ""items\.write""\)", wrapper);
        Assert.Matches(@"\.CanAccessTenant\(__uid, __m0", wrapper);
        Assert.Contains("global::System.Guid.TryParse(__t0, out var __v0)", wrapper, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][APIL-27] a tool with no tenant argument names no candidate tenant; the runtime "
        + "then asks with the user and the permission only")]
    public void A_tenant_free_permission_tool_asks_with_two_arguments()
    {
        var wrapper = Wrapper("MixedPermTool");

        Assert.Matches(@"__authorizer\.HasPermissionAsync\(__user, ""items\.write""\)", wrapper);
        Assert.DoesNotContain("__m0", wrapper, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][APIL-27] the denial row is filed only where it is declared, on the denial "
        + "arm, before the refusal")]
    public void The_denial_row_is_emitted_only_when_declared()
    {
        var declared = Wrapper("TenantDeniedTool");
        var undeclared = Wrapper("TenantPermTool");

        var row = declared.IndexOf(".Record(", StringComparison.Ordinal);
        Assert.True(row > declared.IndexOf(".HasPermissionAsync(", StringComparison.Ordinal));
        Assert.True(row < declared.IndexOf("\"Forbidden\"", row, StringComparison.Ordinal));
        Assert.DoesNotContain(".Record(", undeclared, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R2-F07] a [RequirePermission] whose argument is not a string still makes "
        + "the tool private and asks the (empty) permission, rather than becoming no gate")]
    public void A_null_permission_is_still_a_gate()
    {
        var built = Compile(DeclaredPlainVariant("""
            public class T
            {
                [RequirePermission(null!)]
                [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
                [McpTool("t.null", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Null() => Act.Run();
            }
            """));

        var wrapper = McpSecurityHarness.Wrapper(built.Tools, "TNullTool");
        Assert.Contains("\"Unauthorized\"", wrapper, StringComparison.Ordinal);
        Assert.Matches(@"__authorizer\.HasPermissionAsync\(__user, """"\)", wrapper);
    }
}
