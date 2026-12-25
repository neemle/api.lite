using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityHarness;
using Static = Neemle.ApiLite.Tests.McpSecurityFixtures;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpVisibilityGeneratedParityTests
{
    private static readonly string Plain = VisibilityHost.Plain;
    private static readonly string Granted = VisibilityHost.Granted;
    private const string Resource = "22222222-2222-2222-2222-222222222222";
    private const string Unauthorized = "Unauthorized";
    private const string Forbidden = "Forbidden";
    private const string Ran = "ran";

    private static readonly string RootArguments = $$"""{"tenantId":"{{Resource}}"}""";

    private static void Configure()
    {
        Static.Reset();
        Static.Decide = (user, permission, _) => user == Granted && permission == "items.write";
        Static.Owner = Guid.Parse(Plain);
        Static.Member = true;
        Static.CanMutate = true;
        Static.ScopeTenant = Guid.Parse(Resource);
        Static.HoldsPermission = true;
    }

    private static async Task<string[]> ListedAsync(Built built, string? caller)
    {
        var services = new ServiceCollection().AddSingleton<IAuthorizer, Static.Authorizer>();
        await using var provider = services.BuildServiceProvider();
        using var request = JsonDocument.Parse("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""");
        var wire = await built.Registration.Create(provider).AnswerAsync(
            "tools/list", request.RootElement.Clone(), "1", new McpCaller(caller), provider, new ApiLiteOptions());
        return VisibilityCallers.NamesOf(wire);
    }

    public static TheoryData<string, string, string?, bool, string> Rows => new()
    {
        { "open.ping", "{}", null, true, Ran },
        { "open.ping", "{}", Plain, true, Ran },
        { "mixed.auth", "{}", null, false, Unauthorized },
        { "mixed.auth", "{}", Plain, true, Ran },
        { "mixed.current", "{}", null, false, Unauthorized },
        { "mixed.perm", "{}", null, false, Unauthorized },
        { "mixed.perm", "{}", Plain, false, Forbidden },
        { "mixed.perm", "{}", Granted, true, Ran },
        { "class.a", "{}", VisibilityHost.NotAGuid, false, CurrentUserRefusal.Text },
        { "role.noauth", "{\"tenantId\":\"" + Resource + "\"}", null, true, Ran },
    };

    [Theory(DisplayName = "[SEC][UC-042][APIL-104 AC2b] over ten (tool, caller) rows of the generated fixture the "
                          + "list shows the tool exactly when the real generated call is not refused at the "
                          + "authentication or permission stage")]
    [MemberData(nameof(Rows))]
    public async Task The_list_agrees_with_the_generated_call(
        string tool, string arguments, string? caller, bool listed, string outcome)
    {
        Configure();
        var shown = (await ListedAsync(DeclaredPlainFixture, caller)).Contains(tool);
        Configure();
        var answer = CallOn(DeclaredPlainFixture, tool, arguments, caller);

        var refused = answer.IsError && answer.Text is Unauthorized or Forbidden or CurrentUserRefusal.Text;
        Assert.Equal(outcome, refused ? answer.Text : Ran);
        Assert.Equal(listed, shown);
        Assert.Equal(shown, !refused);
    }

    public static TheoryData<string, string, bool, string> BoundRows => new()
    {
        { "role.owner", RootArguments, false, Unauthorized },
        { "role.owner", RootArguments, true, Ran },
        { "access.tenant", RootArguments, true, Ran },
        { "order.all", RootArguments, true, Forbidden },
    };

    [Theory(DisplayName = "[SEC][UC-042][APIL-104 AC2b] a ResourceBound generated tool is listed to every "
                          + "authenticated caller and to no anonymous one, and its call may still refuse: the "
                          + "list cannot know the resource")]
    [MemberData(nameof(BoundRows))]
    public async Task A_bound_tool_is_listed_to_a_user_though_the_call_may_refuse(
        string tool, string arguments, bool authenticated, string outcome)
    {
        Configure();
        if (outcome == Forbidden) Static.Decide = (_, _, _) => false;
        var caller = authenticated ? Plain : null;

        var shown = (await ListedAsync(DeclaredPlainFixture, caller)).Contains(tool);
        Configure();
        if (outcome == Forbidden) Static.Decide = (_, _, _) => false;
        var answer = CallOn(DeclaredPlainFixture, tool, arguments, caller);

        Assert.Equal(authenticated, shown);
        Assert.Equal(outcome, answer.IsError ? answer.Text : Ran);
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-104 AC9] every generated tool of the fixture host has a ToolAccess row, "
                        + "and no row names a tool the host does not have")]
    public void Every_generated_tool_has_a_row()
    {
        using var provider = new ServiceCollection().BuildServiceProvider();
        var host = DeclaredPlainFixture.Registration.Create(provider);

        var tools = host.BaseTools.Select(tool => tool.Name).Order(StringComparer.Ordinal).ToArray();
        var rows = host.AccessRows.Keys.Order(StringComparer.Ordinal).ToArray();

        Assert.NotEmpty(tools);
        Assert.Equal(tools, rows);
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-104 AC2b] the list asks the authorizer about the user as the caller spelt "
                        + "it and about the permission of the row, and never asks for a caller that is no user")]
    public async Task The_list_asks_the_authorizer_as_the_call_does()
    {
        Configure();
        await ListedAsync(DeclaredPlainFixture, null);
        await ListedAsync(DeclaredPlainFixture, VisibilityHost.NotAGuid);
        Assert.Empty(Static.Asked);

        await ListedAsync(DeclaredPlainFixture, Granted);

        Assert.Contains($"{Granted}|items.write|", Static.Asked);
        Assert.All(Static.Asked, asked => Assert.StartsWith(Granted + "|", asked, StringComparison.Ordinal));
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-104 AC1] over the generated fixture an anonymous caller sees exactly the "
                        + "tools whose row is Public and not resource bound, a user without a permission the ones "
                        + "it may call, and a granted user the permissioned ones too")]
    public async Task The_generated_list_follows_the_rows()
    {
        Configure();
        var anonymous = await ListedAsync(DeclaredPlainFixture, null);
        var plain = await ListedAsync(DeclaredPlainFixture, Plain);
        var granted = await ListedAsync(DeclaredPlainFixture, Granted);

        string[] open = ["access.public", "derived.ping", "mixed.public", "open.ping", "role.noauth"];
        Assert.Equal(open, anonymous.Order(StringComparer.Ordinal));
        Assert.DoesNotContain("mixed.perm", plain);
        Assert.Contains("mixed.auth", plain);
        Assert.Contains("role.owner", plain);
        Assert.Contains("mixed.perm", granted);
        Assert.True(open.All(plain.Contains) && plain.Length > anonymous.Length && granted.Length > plain.Length);
    }
}
