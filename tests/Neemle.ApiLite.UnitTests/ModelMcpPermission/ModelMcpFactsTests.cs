using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class ModelMcpFactsTests
{
    private static readonly Guid A = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid B = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid S = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid N = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private static readonly Guid P = PermissionSession.Parent;

    private static readonly string Empty = Stage();

    private static PermissionSession Start() => new(ModelMcpPermissionHosts.Shared.Value);

    private static string Stage(Guid? t = null, Guid? s = null, string? o = null, int? p = null, Guid? n = null) =>
        $"stage:t={t};s={s};o={o};p={p};n={n}";

    private static string Arg(string name, object value) => $"{{\"{name}\":\"{value}\"}}";

    private static string Two(Guid a, Guid b) => $"{{\"a\":\"{a}\",\"b\":\"{b}\"}}";

    [Fact(DisplayName = "a Bound tool stamps the host facts member of its model after the access question and "
        + "before the stage")]
    public void A_bound_model_is_stamped_before_the_stage()
    {
        var session = Start();

        var answer = session.Call("f.tenant", Arg("tenantId", A));

        Assert.False(answer.IsError, answer.Wire);
        Assert.Equal([$"reach-tenant:{A}", Stage(t: A)], session.Entries);
        Assert.Equal(1, session.Ran);
    }

    [Fact(DisplayName = "a model with a parent is stamped with the parent id ParentOf answered")]
    public void The_parent_is_stamped_from_parent_of()
    {
        var session = Start();
        session.ScopeTenants[S] = B;

        session.Call("f.scope", Arg("scopeId", S));

        Assert.Equal([$"reach-scope:{S}", $"parent-scope:{S}", Stage(t: B, s: S)], session.Entries);
    }

    [Fact(DisplayName = "a text and an int model stamp their ids and the parent chain, the other members stay empty")]
    public void A_text_chain_is_stamped()
    {
        var session = Start();

        session.Call("f.project", "{\"p\":7}");

        Assert.Equal(["reach-project:7", "parent-project:7", Stage(o: "acme", p: 7)], session.Entries);
    }

    [Fact(DisplayName = "the stage is asked once for each given id of a model, with the facts of that one")]
    public void The_stage_sees_each_given_candidate()
    {
        var session = Start();

        session.Call("f.two", Two(A, B));

        Assert.Equal(
            [$"reach-tenant:{A}", $"reach-tenant:{B}", Stage(t: A), Stage(t: B)], session.Entries);
    }

    [Fact(DisplayName = "a candidate's facts hold its own models only: the member of another model stays empty")]
    public void The_facts_of_one_candidate_do_not_stay_on_the_next()
    {
        var session = Start();

        session.Call("f.mixed", "{\"tenantId\":\"" + A + "\",\"orgId\":\"acme\"}");

        Assert.Equal(
            [$"reach-tenant:{A}", "reach-org:acme", Stage(t: A), Stage(o: "acme")], session.Entries);
    }

    [Theory(DisplayName = "a tool that names nothing, or whose optional ids are absent, asks the stage once with no "
        + "facts")]
    [InlineData("f.none", "{}")]
    [InlineData("f.opt", "{}")]
    [InlineData("f.twoopt", "{}")]
    public void No_given_id_asks_the_stage_once_with_no_facts(string tool, string arguments)
    {
        var session = Start();

        session.Call(tool, arguments);

        Assert.Equal([Empty], session.Entries);
        Assert.Equal(1, session.Ran);
    }

    [Fact(DisplayName = "only the given id of two optional ones reaches the stage")]
    public void Only_the_given_optional_id_is_stamped()
    {
        var session = Start();

        session.Call("f.twoopt", $"{{\"b\":\"{B}\"}}");

        Assert.Equal([$"reach-tenant:{B}", Stage(t: B)], session.Entries);
    }

    [Fact(DisplayName = "a tool that authenticates nobody asks the stage once with no facts and asks no question")]
    public void A_public_tool_is_asked_with_no_facts()
    {
        var session = Start();

        session.Call("f.public", Arg("tenantId", A));

        Assert.Equal([Empty], session.Entries);
    }

    [Fact(DisplayName = "a Resolved tool stamps the model id Resolve answered")]
    public void A_resolved_id_is_stamped()
    {
        var session = Start();

        session.Call("f.resolved", Arg("id", A));

        Assert.Equal([$"resolve:parcel:{A}", $"reach-tenant:{P}", Stage(t: P)], session.Entries);
    }

    [Fact(DisplayName = "a model that declares no question is stamped and asked nothing")]
    public void A_model_with_no_question_is_stamped()
    {
        var session = Start();

        var answer = session.Call("f.note", Arg("noteId", N));

        Assert.False(answer.IsError, answer.Wire);
        Assert.Equal([Stage(n: N)], session.Entries);
    }

    [Fact(DisplayName = "a stage that refuses the facts of one candidate refuses the call, and the action never runs")]
    public void A_stage_refusal_of_one_candidate_refuses_the_call()
    {
        var session = Start();
        session.SetLog("RefuseStageWhen", Stage(t: B)[6..]);

        var answer = session.Call("f.two", Two(A, B));

        Assert.True(answer.IsError);
        Assert.Equal("Forbidden", answer.Text);
        Assert.Equal("forbidden", answer.Kind);
        Assert.Equal(0, session.Ran);
        Assert.Equal([$"reach-tenant:{A}", $"reach-tenant:{B}", Stage(t: A), Stage(t: B)], session.Entries);
    }

    [Fact(DisplayName = "the same stage admits a call whose candidates it does not refuse")]
    public void A_stage_admits_other_candidates()
    {
        var session = Start();
        session.SetLog("RefuseStageWhen", Stage(t: B)[6..]);

        var answer = session.Call("f.two", Two(A, A));

        Assert.False(answer.IsError, answer.Wire);
        Assert.Equal(1, session.Ran);
    }
}
