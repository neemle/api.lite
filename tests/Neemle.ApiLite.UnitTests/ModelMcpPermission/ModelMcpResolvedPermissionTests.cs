using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class ModelMcpResolvedPermissionTests
{
    private static readonly Guid Given = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");

    private static readonly string Question = $"permission-tenant:{PermissionSession.Parent}:items.write";

    private static PermissionSession Start() => new(ModelMcpPermissionHosts.Shared.Value);

    private static McpSecurityHarness.Answer Call(PermissionSession session) =>
        session.Call("p.resolved", $"{{\"id\":\"{Given}\"}}");

    private static string[] Asked(PermissionSession session) =>
        [.. session.Entries.Where(e => e.StartsWith("permission-", StringComparison.Ordinal)
            || e.StartsWith("authorizer:", StringComparison.Ordinal))];

    [Fact(DisplayName = "[SEC][APIL-219] a Resolved tool called with an id asks the permission of the model the id "
        + "resolves to, and runs when it is held")]
    public void A_held_permission_runs_the_resolved_tool()
    {
        var session = Start();

        var answer = Call(session);

        Assert.False(answer.IsError, answer.Wire);
        Assert.Single(session.Entries, e => e.StartsWith("resolve:", StringComparison.Ordinal)
            && e.EndsWith(Given.ToString(), StringComparison.Ordinal));
        Assert.Equal([Question], Asked(session));
        Assert.Equal(1, session.Ran);
    }

    [Fact(DisplayName = "[SEC][APIL-219] a Resolved tool whose caller is denied the permission is refused Forbidden "
        + "and the action does not run")]
    public void A_denied_permission_refuses_the_resolved_tool()
    {
        var session = Start();
        session.Denied.Add(Question);

        var answer = Call(session);

        Assert.True(answer.IsError, answer.Wire);
        Assert.Equal("Forbidden", answer.Text);
        Assert.Equal("forbidden", answer.Kind);
        Assert.Equal([Question], Asked(session));
        Assert.Equal(0, session.Ran);
    }
}
