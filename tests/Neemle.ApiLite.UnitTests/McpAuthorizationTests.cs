using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityFixtures;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

// APIL-27: an [McpTool] action that is [Authorize] or [RequirePermission] is refused over MCP exactly as over REST.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpAuthorizationTests
{
    private static readonly Guid User = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid TenantA = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid Scope = Guid.Parse("66666666-6666-6666-6666-666666666666");
    private static readonly Guid TenantB = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private static Answer Run(string tool, string arguments = "{}", string? caller = null)
    {
        Reset();
        return CallOn(DeclaredFixture, tool, arguments, caller);
    }

    private static void AssertRefused(Answer answer, string text, string kind = "forbidden")
    {
        Assert.True(answer.IsError, answer.Wire);
        Assert.Equal(text, answer.Text);
        Assert.Equal(kind, answer.Kind);
        Assert.Equal(0, McpSecurityFixtures.Ran);
    }

    public static TheoryData<string?, string, string> NoUser() => new()
    {
        { null, "Unauthorized", "forbidden" },
        { "", CurrentUserRefusal.Text, "validation" },
        { "not-a-guid", CurrentUserRefusal.Text, "validation" },
        { "00000000-0000-0000-0000-000000000000", "Unauthorized", "forbidden" },
        { "11111111-1111-1111", CurrentUserRefusal.Text, "validation" },
    };

    [Theory(DisplayName = "[SEC][APIL-27] an anonymous, empty, Guid.Empty or malformed caller is refused "
        + "on an [Authorize] tool before anything runs")]
    [MemberData(nameof(NoUser))]
    public void No_user_is_refused_on_an_authorize_method(string? caller, string text, string kind)
    {
        var answer = Run("mixed.auth", caller: caller);

        AssertRefused(answer, text, kind);
        Assert.Empty(Order);
        Assert.Empty(Asked);
    }

    [Theory(DisplayName = "[SEC][APIL-27] a class-level [Authorize] refuses every [McpTool] action of the class")]
    [InlineData("class.a")]
    [InlineData("class.b")]
    public void No_user_is_refused_on_a_class_level_authorize(string tool)
    {
        AssertRefused(Run(tool), "Unauthorized");
        Assert.Empty(Order);
    }

    [Fact(DisplayName = "[SEC][APIL-27] a [CurrentUser] parameter makes the tool private")]
    public void No_user_is_refused_on_a_current_user_parameter()
    {
        AssertRefused(Run("mixed.current"), "Unauthorized");
        Assert.Empty(Order);
    }

    [Fact(DisplayName = "[SEC][APIL-27] [RequirePermission] without [Authorize] still requires "
        + "authentication, and the authorizer is not asked about nobody")]
    public void No_user_is_refused_before_the_permission_is_asked()
    {
        AssertRefused(Run("mixed.perm"), "Unauthorized");
        Assert.Empty(Asked);
    }

    [Theory(DisplayName = "[SEC][APIL-27] an authenticated caller runs a private tool that asks nothing more")]
    [InlineData("mixed.auth")]
    [InlineData("class.a")]
    [InlineData("mixed.current")]
    public void A_user_runs_a_private_tool(string tool)
    {
        var answer = Run(tool, caller: User.ToString());

        Assert.False(answer.IsError, answer.Wire);
        Assert.Equal(1, McpSecurityFixtures.Ran);
    }

    [Fact(DisplayName = "[SEC][APIL-27] a tool in a class with mixed attributes: the public tool stays "
        + "public, anonymous callers included")]
    public void A_public_tool_of_a_mixed_class_stays_public()
    {
        var answer = Run("mixed.public");

        Assert.False(answer.IsError, answer.Wire);
        Assert.Equal(["stage", "action"], Order);
        Assert.Empty(Asked);
    }

    [Fact(DisplayName = "[SEC][APIL-27] a denied permission answers 'Forbidden' with the REST text, the "
        + "action does not run, and the authorizer was asked with the user and permission")]
    public void A_denied_permission_is_refused()
    {
        Decide = (_, _, _) => false;

        Reset();
        Decide = (_, _, _) => false;
        var answer = CallOn(DeclaredFixture, "mixed.perm", "{}", User.ToString());

        AssertRefused(answer, "Forbidden");
        Assert.Equal([$"{User}|items.write|"], Asked);
    }

    [Fact(DisplayName = "[SEC][APIL-27] a granted permission runs the action")]
    public void A_granted_permission_runs()
    {
        var answer = Run("mixed.perm", caller: User.ToString());

        Assert.False(answer.IsError, answer.Wire);
        Assert.Equal(1, McpSecurityFixtures.Ran);
        Assert.Equal([$"{User}|items.write|"], Asked);
    }

    [Fact(DisplayName = "[SEC][APIL-27] the permission is asked with the tenant the tool's tenancy argument names")]
    public void The_tenant_argument_is_the_tenant_of_the_question()
    {
        var answer = Run("tenant.perm", $$"""{"tenantId":"{{TenantA}}"}""", User.ToString());

        Assert.False(answer.IsError, answer.Wire);
        Assert.Equal([$"{User}|items.write|{TenantA}"], Asked);
    }

    [Fact(DisplayName = "[SEC][APIL-27] a tool with two declared tenant arguments asks the permission for "
        + "each, and one refusal refuses the call")]
    public void Every_declared_tenant_is_asked()
    {
        Reset();
        Decide = (_, _, tenant) => tenant == TenantA;
        var answer = CallOn(DeclaredFixture, "tenant.two", $$"""{"tenantA":"{{TenantA}}","tenantB":"{{TenantB}}"}""", User.ToString());

        AssertRefused(answer, "Forbidden");
        Assert.Equal([$"{User}|items.write|{TenantA}", $"{User}|items.write|{TenantB}"], Asked);
    }

    [Fact(DisplayName = "[SEC][APIL-27][F01] a scope-bound tool asks the permission about the scope's tenant, as REST "
        + "does: held in that tenant passes, held in another tenant only is refused")]
    public void A_scope_bound_tool_asks_about_the_scope_tenant()
    {
        var arguments = $$"""{"scopeId":"{{Scope}}"}""";
        Reset();
        ScopeTenant = TenantA;
        Decide = (_, _, tenant) => tenant == TenantA;
        var held = CallOn(DeclaredFixture, "scope.perm", arguments, User.ToString());
        Assert.False(held.IsError, held.Wire);
        Assert.Equal([$"{User}|items.write|{TenantA}"], Asked);

        Reset();
        ScopeTenant = TenantA;
        Decide = (_, _, tenant) => tenant == TenantB;
        AssertRefused(CallOn(DeclaredFixture, "scope.perm", arguments, User.ToString()), "Forbidden");
        Assert.Equal([$"{User}|items.write|{TenantA}"], Asked);
    }

    [Fact(DisplayName = "[SEC][APIL-27][F01] a scope that belongs to no tenant is refused and the permission is "
        + "not asked; when the tool also names a tenant, the tenant argument and the scope's tenant are asked in "
        + "declaration order (declared form; the Legacy form asked the scope's tenant first)")]
    public void The_scope_tenant_and_the_tenant_argument_are_asked()
    {
        Reset();
        AssertRefused(
            CallOn(DeclaredFixture, "scope.perm", $$"""{"scopeId":"{{Scope}}"}""", User.ToString()), "Forbidden");
        Assert.Equal([$"CanAccessScope|{User}|{Scope}", $"ScopeTenantId|{Scope}"], Access);
        Assert.Empty(Asked);

        Reset();
        ScopeTenant = TenantA;
        CallOn(DeclaredFixture, "scope.both", $$"""{"tenantId":"{{TenantB}}","scopeId":"{{Scope}}"}""", User.ToString());
        Assert.Equal([$"{User}|items.write|{TenantB}", $"{User}|items.write|{TenantA}"], Asked);

        Reset();
        AssertRefused(
            CallOn(
                DeclaredFixture, "scope.both", $$"""{"tenantId":"{{TenantB}}","scopeId":"{{Scope}}"}""", User.ToString()),
            "Forbidden");
        Assert.Equal(
            [$"CanAccessTenant|{User}|{TenantB}", $"CanAccessScope|{User}|{Scope}", $"ScopeTenantId|{Scope}"], Access);
        Assert.Empty(Asked);
    }

    [Fact(DisplayName = "[SEC][APIL-27] order: authentication is answered before the model access, "
        + "which is answered before the stage and the permission")]
    public void The_gates_are_reached_in_the_rest_order()
    {
        var granted = Run("tenant.perm", $$"""{"tenantId":"{{TenantA}}"}""", User.ToString());

        Assert.False(granted.IsError, granted.Wire);
        Assert.Equal(["access", "stage", "permission", "action"], Order);
        Assert.Equal([$"CanAccessTenant|{User}|{TenantA}"], Access);

        AssertRefused(Run("tenant.perm", $$"""{"tenantId":"{{TenantA}}"}"""), "Unauthorized");
        Assert.Empty(Order);
    }

    [Fact(DisplayName = "[SEC][APIL-27] a model that refuses the caller answers 'Forbidden' before the stage "
        + "and the permission are reached")]
    public void A_refusing_model_gate_answers_first()
    {
        Reset();
        CanTenant = false;
        var answer = CallOn(DeclaredFixture, "tenant.perm", $$"""{"tenantId":"{{TenantA}}"}""", User.ToString());

        AssertRefused(answer, "Forbidden");
        Assert.Equal(["access"], Order);
        Assert.Equal([$"CanAccessTenant|{User}|{TenantA}"], Access);
        Assert.Empty(Asked);
    }

    [Fact(DisplayName = "[SEC][APIL-27] a tool that needs no permission never asks the authorizer, and runs "
        + "with none registered")]
    public void A_public_tool_resolves_no_authorizer()
    {
        Reset();
        var answer = CallOn(DeclaredFixture, "open.ping", "{}", null, new Setup(Authorizer: false));

        Assert.False(answer.IsError, answer.Wire);
        Assert.Empty(Asked);
    }

    [Fact(DisplayName = "[SEC][APIL-27][F07] an anonymous caller learns nothing from an argument error: "
        + "'Unauthorized' before any binding")]
    public void Authentication_precedes_argument_binding()
    {
        var arguments = """{"tenantId":"not-a-guid"}""";

        var anonymous = Run("tenant.perm", arguments);
        var authenticated = Run("tenant.perm", arguments, User.ToString());

        AssertRefused(anonymous, "Unauthorized");
        Assert.Equal("tenantId must be a valid guid", authenticated.Text);
    }

    [Fact(DisplayName = "[SEC][APIL-27][F11] the empty tenant id is refused like a text that is no id: the "
        + "permission is not asked about it")]
    public void The_empty_tenant_is_refused()
    {
        var answer = Run("tenant.perm", $$"""{"tenantId":"{{Guid.Empty}}"}""", User.ToString());

        IdentifierRefusalTests.AssertInvalid(answer, "tenantId must be a valid guid");
        Assert.Equal(0, McpSecurityFixtures.Ran);
        Assert.Empty(Asked);
    }

    [Fact(DisplayName = "[SEC][APIL-27][F05] attributes of a base class are read by neither surface: REST "
        + "and MCP agree that the derived tool is public")]
    public void A_base_class_attribute_is_read_by_neither_surface()
    {
        var answer = Run("derived.ping");

        Assert.False(answer.IsError, answer.Wire);
        Assert.Equal(1, McpSecurityFixtures.Ran);
    }

    [Fact(DisplayName = "[SEC][APIL-27] the refusal texts are the REST texts")]
    public void The_texts_are_the_rest_texts()
    {
        Assert.Equal(ApiHelpers.UnauthorizedText, Generator.McpToolGenerator.UnauthorizedText);
        Assert.Equal(ApiHelpers.ForbiddenText, Generator.McpToolGenerator.ForbiddenText);
        Assert.Equal("{\"error\":\"Unauthorized\"}", Body(ApiHelpers.Unauthorized()));
        Assert.Equal("{\"error\":\"Forbidden\"}", Body(ApiHelpers.Forbidden()));
    }

    private static string Body(IResult result)
    {
        var ctx = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider(),
        };
        ctx.Response.Body = new MemoryStream();
        result.ExecuteAsync(ctx).GetAwaiter().GetResult();
        return System.Text.Encoding.UTF8.GetString(((MemoryStream)ctx.Response.Body).ToArray());
    }
}
