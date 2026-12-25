using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class ModelMcpRootPermissionTests
{
    private static readonly Guid A = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid B = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid S1 = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid S2 = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid N = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private static readonly Guid P = PermissionSession.Parent;

    private static PermissionSession Start() => new(ModelMcpPermissionHosts.Shared.Value);

    private static string Root(Guid tenant) => $"permission-tenant:{tenant}:items.write";

    private static string Plain(Guid? id = null) => $"authorizer:items.write:{id}";

    private static string Arg(string name, object value) => $"{{\"{name}\":\"{value}\"}}";

    private static string Two(string a, string b) => $"{{\"a\":\"{a}\",\"b\":\"{b}\"}}";

    private static string[] Asked(PermissionSession session) =>
        [.. session.Entries.Where(e => e.StartsWith("permission-", StringComparison.Ordinal)
            || e.StartsWith("authorizer:", StringComparison.Ordinal))];

    private static void Refused(PermissionSession session, McpSecurityHarness.Answer answer)
    {
        Assert.True(answer.IsError);
        Assert.Equal("Forbidden", answer.Text);
        Assert.Equal("forbidden", answer.Kind);
        Assert.Equal(0, session.Ran);
    }

    [Fact(DisplayName = "a tool naming a model asks the permission of the root model's declared method with the "
        + "root id, after the stage")]
    public void The_root_method_is_asked_after_the_stage()
    {
        var session = Start();

        var answer = session.Call("p.tenant", Arg("tenantId", A));

        Assert.False(answer.IsError, answer.Wire);
        Assert.Equal(
            [$"reach-tenant:{A}", $"stage:t={A};s=;o=;p=;n=", Root(A)], session.Entries);
        Assert.Equal(1, session.Ran);
    }

    [Fact(DisplayName = "the permission of a model with a parent is asked of its root, with the id ParentOf answered")]
    public void The_root_of_a_chain_is_asked()
    {
        var session = Start();
        session.ScopeTenants[S1] = B;

        session.Call("p.scope", Arg("scopeId", S1));

        Assert.Equal([Root(B)], Asked(session));
    }

    [Fact(DisplayName = "several scopes of one root ask the root once, scopes of two roots ask each root")]
    public void An_equal_root_is_asked_once()
    {
        var session = Start();
        session.Call("p.scopes", Two(S1.ToString(), S2.ToString()));
        Assert.Equal([Root(P)], Asked(session));

        session = Start();
        session.ScopeTenants[S2] = B;
        session.Call("p.scopes", Two(S1.ToString(), S2.ToString()));
        Assert.Equal([Root(P), Root(B)], Asked(session));
    }

    [Fact(DisplayName = "two tenants ask each, an equal tenant is asked once, and every question must hold")]
    public void Every_distinct_root_must_hold()
    {
        var session = Start();
        session.Call("p.two", Two(A.ToString(), B.ToString()));
        Assert.Equal([Root(A), Root(B)], Asked(session));

        session = Start();
        session.Call("p.two", Two(A.ToString(), A.ToString()));
        Assert.Equal([Root(A)], Asked(session));

        session = Start();
        session.Denied.Add(Root(B));
        Refused(session, session.Call("p.two", Two(A.ToString(), B.ToString())));
        Assert.Equal([Root(A), Root(B)], Asked(session));

        session = Start();
        session.Denied.Add(Root(A));
        Refused(session, session.Call("p.two", Two(A.ToString(), B.ToString())));
        Assert.Equal([Root(A)], Asked(session));
    }

    [Theory(DisplayName = "a tool using one root three times asks each distinct root once, whatever the order")]
    [InlineData("ABA", 2)]
    [InlineData("AAB", 2)]
    [InlineData("BAA", 2)]
    [InlineData("ABB", 2)]
    [InlineData("AAA", 1)]
    public void Three_uses_ask_each_distinct_root_once(string order, int distinct)
    {
        var session = Start();
        var ids = order.Select(letter => letter == 'A' ? A : B).ToArray();

        session.Call("p.three", $"{{\"a\":\"{ids[0]}\",\"b\":\"{ids[1]}\",\"c\":\"{ids[2]}\"}}");

        Assert.Equal(distinct, Asked(session).Length);
        Assert.Equal(distinct, Asked(session).Distinct().Count());
    }

    [Fact(DisplayName = "the service of a root that lives in another class than the model of the tool is a "
        + "start-up requirement")]
    public void The_root_service_is_a_start_up_requirement()
    {
        var built = ModelMcpRun.Compile(ModelMcpPermissionHosts.ScopeOnlySource());

        Assert.Contains("PmRootAccess", built.RegistrationText, StringComparison.Ordinal);
        Assert.Contains("PmAccess", built.RegistrationText, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a tenant and a scope of another tenant are two roots, of the same tenant one")]
    public void A_tenant_and_its_scope_share_a_root()
    {
        var session = Start();
        session.ScopeTenants[S1] = A;
        session.Call("p.tenantscope", $"{{\"tenantId\":\"{A}\",\"scopeId\":\"{S1}\"}}");
        Assert.Equal([Root(A)], Asked(session));

        session = Start();
        session.ScopeTenants[S1] = B;
        session.Call("p.tenantscope", $"{{\"tenantId\":\"{A}\",\"scopeId\":\"{S1}\"}}");
        Assert.Equal([Root(A), Root(B)], Asked(session));
    }

    [Fact(DisplayName = "[APIL-199] a root with no declared Permission method is asked of the plain authorizer with no "
        + "id, whatever its id type")]
    public void A_root_without_a_permission_method_asks_the_authorizer()
    {
        var session = Start();
        session.Call("p.note", Arg("noteId", N));
        Assert.Equal([Plain()], Asked(session));

        session = Start();
        session.Call("p.org", Arg("orgId", "acme"));
        Assert.Equal([Plain()], Asked(session));

        session = Start();
        session.Call("p.project", "{\"p\":7}");
        Assert.Equal([Plain()], Asked(session));
    }

    [Fact(DisplayName = "a tool of two roots asks each in the order of its declarations, and a refusal stops it")]
    public void Two_different_roots_are_both_asked()
    {
        var session = Start();
        session.Call("p.mixed", $"{{\"tenantId\":\"{A}\",\"orgId\":\"acme\"}}");
        Assert.Equal([Root(A), Plain()], Asked(session));

        session = Start();
        session.Denied.Add("authorizer:items.write");
        Refused(session, session.Call("p.mixed", $"{{\"tenantId\":\"{A}\",\"orgId\":\"acme\"}}"));
        Assert.Equal([Root(A), Plain()], Asked(session));
    }

    [Fact(DisplayName = "a tool that names no model asks the plain authorizer once with no id")]
    public void No_model_asks_the_plain_authorizer()
    {
        var session = Start();

        session.Call("p.none", "{}");

        Assert.Equal([Plain()], Asked(session));
        Assert.Equal(1, session.Ran);
    }

    [Fact(DisplayName = "optional ids that are all absent ask the plain authorizer once, a given one asks its root")]
    public void Absent_optional_ids_ask_the_plain_authorizer()
    {
        var session = Start();
        session.Call("p.opt", "{}");
        Assert.Equal([Plain()], Asked(session));

        session = Start();
        session.Call("p.twoopt", "{}");
        Assert.Equal([Plain()], Asked(session));

        session = Start();
        session.Call("p.opt", Arg("tenantId", A));
        Assert.Equal([Root(A)], Asked(session));

        session = Start();
        session.Call("p.twoopt", $"{{\"b\":\"{B}\"}}");
        Assert.Equal([Root(B)], Asked(session));
    }

    [Fact(DisplayName = "a refused plain question refuses the call Forbidden")]
    public void A_refused_plain_question_refuses()
    {
        var session = Start();
        session.Denied.Add("authorizer:items.write");

        Refused(session, session.Call("p.none", "{}"));
    }

    [Fact(DisplayName = "a refused permission is the Forbidden tool error and the action never runs")]
    public void A_refused_permission_refuses()
    {
        var session = Start();
        session.Denied.Add(Root(A));

        Refused(session, session.Call("p.tenant", Arg("tenantId", A)));
    }

    [Theory(DisplayName = "an empty id, an id that is no id and an empty parent are refused before any "
        + "permission is asked")]
    [InlineData("p.text", "{\"ws\":\"\"}", "ws must not be empty")]
    [InlineData("p.text", "{\"ws\":\"not-an-id\"}", "ws must be a valid guid")]
    [InlineData("p.text", "{\"ws\":\"00000000-0000-0000-0000-000000000000\"}", "ws must be a valid guid")]
    [InlineData("p.scope", "{\"scopeId\":\"33333333-3333-3333-3333-333333333333\"}", null)]
    public void A_bad_root_is_refused_unasked(string tool, string arguments, string? unreadable)
    {
        var session = Start();
        if (unreadable is null) session.ScopeTenants[S1] = Guid.Empty;

        var answer = session.Call(tool, arguments);

        if (unreadable is null) Refused(session, answer);
        else IdentifierRefusalTests.AssertInvalid(answer, unreadable);
        Assert.Equal(0, session.Ran);

        Assert.Empty(Asked(session));
    }

    [Fact(DisplayName = "a Resolved id that resolves to the empty id refuses Forbidden before any permission is "
        + "asked")]
    public void An_empty_resolved_root_is_refused_unasked()
    {
        var session = Start();
        session.SetLog("Resolved", Guid.Empty);

        Refused(session, session.Call("p.resolved", Arg("id", A)));

        Assert.Empty(Asked(session));
    }

    [Fact(DisplayName = "a refused access question asks no permission")]
    public void A_refused_reach_asks_no_permission()
    {
        var session = Start();
        session.Denied.Add($"reach-tenant:{A}");

        Refused(session, session.Call("p.tenant", Arg("tenantId", A)));

        Assert.Empty(Asked(session));
    }
}
