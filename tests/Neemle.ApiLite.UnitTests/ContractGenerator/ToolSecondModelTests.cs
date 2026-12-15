using Xunit;
using static Neemle.ApiLite.Tests.RemedyRun;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ToolSecondModelTests
{
    private const string OnTenant = "[McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = \"tenantId\")] ";

    private const string OnUser = "[McpAccess(McpAccessClass.Bound, Model = \"userId\", Arg = \"userId\")] ";

    private const string Open = "[McpAccess(McpAccessClass.Unscoped, Reason = \"open\")] ";

    private const string Unmarked = "mark the tool [McpAccess(McpAccessClass.Unscoped, Reason = ...)]";

    private const string Add = "[McpAccess(McpAccessClass.Bound, Model = \"userId\", Arg = \"userId\")]";

    private const string Both = "{\"tenantId\":\"" + Id + "\",\"userId\":\"" + Id + "\"}";

    private const string One = "{\"userId\":\"" + Id + "\"}";

    private static string Tools(string access, string parameters, string attributes = "") =>
        $"public class Tools {{ {Tool}{attributes}{access}[Authorize] "
        + $"public Task<Outcome<Thing>> Run({parameters}) => {Done}; }}\n";

    private static string Missing(string carrier, string path, string by) =>
        $"APILITE064: {carrier}: parameter '{path}' names 'userId', a model assembly {by} declares, but this "
        + "project, which generates the call, does not, so its caller is never asked about that model; ";

    private const string Here = "declare the model here with [assembly: ApiLiteModel]";

    private const string Reasonless = "give its Unscoped [McpAccess] a Reason, or ";

    [Theory(DisplayName = "[SEC][APIL-199] H1.6 an own tool with no Bound access is given one or marked Unscoped")]
    [InlineData("")]
    [InlineData("[McpAccess(McpAccessClass.Unscoped)] ")]
    [InlineData("[McpAccess(McpAccessClass.Unscoped, AbsentReason = \"x\")] ")]
    public async Task A_tool_without_a_bound_access_is_given_one_or_marked(string access)
    {
        var users = Declaring("Accounts", Users);

        var refused = PlacementRun.Build("Host", Hosting + Tools(access, "Guid userId"), users);

        Refused(refused, Missing("Tools.Run", "userId", users.Name) + (access.Length == 0
            ? Here + " and give the tool " + Add + ", or " + Unmarked
            : Reasonless + Here + " and replace it with " + Add));
        await Mcp(PlacementRun.Build("Host", Users + Hosting + Tools(OnUser, "Guid userId"), users), One, "other");
        await Mcp(PlacementRun.Build("Host", Hosting + Tools(Open, "Guid userId"), users), One, "");
    }

    [Fact(DisplayName = "[SEC][APIL-199] H1.6 and L1 declaring is enough for a tool bound elsewhere, and a second "
        + "Bound asks both")]
    public async Task A_bound_tool_is_declared_and_bound_again_to_be_asked()
    {
        var users = Declaring("Accounts", Users);
        const string parameters = "Guid tenantId, Guid userId";
        var head = PlacementRun.Model + Hosting;
        var declared = PlacementRun.Model + Users + Hosting;

        var refused = PlacementRun.Build("Host", head + Tools(OnTenant, parameters), users);

        Refused(refused, Missing("Tools.Run", "userId", users.Name) + Here
            + "; to have the caller asked about it, also add " + Add + " beside the tool's other [McpAccess]");
        await Mcp(PlacementRun.Build("Host", declared + Tools(OnTenant, parameters), users), Both, "reach");
        await Mcp(
            PlacementRun.Build("Host", declared + Tools(OnTenant + OnUser, parameters), users), Both, "reach,other");
    }

    [Fact(DisplayName = "[SEC][APIL-199] H1.6 a referenced tool with an access is declared here, or bound by its "
        + "library, or dropped")]
    public async Task A_referenced_tool_with_an_access_is_declared_bound_or_dropped()
    {
        var users = Declaring("Accounts", Users);
        const string parameters = "Guid tenantId, Guid userId";
        var shop = Declaring("Shop", PlacementRun.Model + Tools(OnTenant, parameters));
        var head = PlacementRun.Model + Hosting;
        var declared = PlacementRun.Model + Users + Hosting;

        var refused = PlacementRun.Build("Host", head, shop, users);

        Refused(refused, Missing($"Tools.Run (assembly {shop.Name})", "userId", users.Name) + Here
            + $"; to have the caller asked about it, {shop.Name} must add " + Add
            + $"; or remove the reference to {shop.Name}");
        await Mcp(PlacementRun.Build("Host", declared, shop, users), Both, "reach");
        var bound = Declaring("Shop", PlacementRun.Model + Users + Tools(OnTenant + OnUser, parameters));
        await Mcp(PlacementRun.Build("Host", declared, bound, users), Both, "reach,other");
        Clean(PlacementRun.Build("Host", head, users));
    }

    [Fact(DisplayName = "[SEC][APIL-199] H1.6 a referenced tool with no access is given one by its library or "
        + "dropped")]
    public async Task A_referenced_tool_without_an_access_is_given_one_there()
    {
        var users = Declaring("Accounts", Users);
        var shop = Declaring("Shop", Tools("", "Guid userId"));

        var refused = PlacementRun.Build("Host", Hosting, shop, users);

        Refused(refused, Missing($"Tools.Run (assembly {shop.Name})", "userId", users.Name)
            + $"{shop.Name} must give the tool an [McpAccess] (Bound to 'userId' to have it asked) and this project "
            + $"declare the model with [assembly: ApiLiteModel], or remove the reference to {shop.Name}");
        var given = Declaring("Shop", Users + Tools(OnUser, "Guid userId"));
        await Mcp(PlacementRun.Build("Host", Users + Hosting, given, users), One, "other");
        Clean(PlacementRun.Build("Host", Hosting, users));
    }

    [Fact(DisplayName = "[SEC][APIL-199] H1.6 the message names the argument that carries the id, not the member")]
    public async Task A_body_member_is_bound_by_its_argument_name()
    {
        var users = Declaring("Accounts", Users);
        var body = "public sealed record Wipe(Guid UserId);\n" + Tools("", "Wipe body");

        var refused = PlacementRun.Build("Host", Hosting + body, users);

        Refused(refused, Missing("Tools.Run", "body.UserId", users.Name) + Here + " and give the tool " + Add
            + ", or " + Unmarked);
        var followed = "public sealed record Wipe(Guid UserId);\n" + Tools(OnUser, "Wipe body");
        await Mcp(PlacementRun.Build("Host", Users + Hosting + followed, users), One, "other");
    }

    [Fact(DisplayName = "[SEC][APIL-199] H1.6 a member no argument carries is not offered a Bound access")]
    public void A_member_of_a_set_is_not_offered_a_bound_access()
    {
        var users = Declaring("Accounts", Users);
        var body = "public sealed record Part(Guid UserId);\n" + Tools("", "List<Part> parts");

        var refused = PlacementRun.Build("Host", Hosting + body, users);

        Refused(refused, Missing("Tools.Run", "parts.UserId", users.Name) + Here + " and give the tool an "
            + "[McpAccess], or " + Unmarked);
        Clean(PlacementRun.Build("Host", Hosting + body.Replace(
            Tool + "[Authorize]", Tool + Open + "[Authorize]"), users));
    }

    [Theory(DisplayName = "[SEC][APIL-199] H1.6 a member of a set on a tool that already has an access is declared "
        + "or the reference removed")]
    [InlineData(OnTenant, "declare the model here with [assembly: ApiLiteModel]", ", or remove the reference to {0}")]
    [InlineData("", "{0} must give the tool an [McpAccess] and this project declare the model with "
        + "[assembly: ApiLiteModel], or remove the reference to {0}", "")]
    public void A_member_of_a_referenced_set_is_declared_or_dropped(string access, string remedy, string tail)
    {
        var users = Declaring("Accounts", Users);
        var body = "public sealed record Part(Guid UserId);\n" + Tools(access, "Guid tenantId, List<Part> parts");
        var shop = Declaring("Shop", PlacementRun.Model + body);

        var refused = PlacementRun.Build("Host", PlacementRun.Model + Hosting, shop, users);

        Assert.Contains(Missing($"Tools.Run (assembly {shop.Name})", "parts.UserId", users.Name)
            + (remedy + tail).Replace("{0}", shop.Name, StringComparison.Ordinal), refused.Errors);
        Clean(PlacementRun.Build("Host", PlacementRun.Model + Hosting, users));
    }

    [Fact(DisplayName = "[SEC][APIL-199] H1.6 a tool with a Resolved access counts as one that already asks")]
    public void A_resolved_access_is_not_offered_unscoped()
    {
        var users = Declaring("Accounts", Users);
        const string resolved = "[McpAccess(McpAccessClass.Resolved, Model = \"tenantId\", Kind = \"k\", "
            + "IdArg = \"userId\")] ";

        var refused = PlacementRun.Build("Host", Hosting + Tools(resolved, "Guid userId"), users);

        Assert.Contains(Missing("Tools.Run", "userId", users.Name) + Here
            + "; to have the caller asked about it, also add " + Add + " beside the tool's other [McpAccess]",
            refused.Errors);
    }

    [Fact(DisplayName = "[SEC][APIL-199] H1.6 a member of a set on an own bound tool is declared")]
    public async Task A_member_of_an_own_set_on_a_bound_tool_is_declared()
    {
        var users = Declaring("Accounts", Users);
        var body = "public sealed record Part(Guid UserId);\n" + Tools(OnTenant, "Guid tenantId, List<Part> parts");

        var refused = PlacementRun.Build("Host", PlacementRun.Model + Hosting + body, users);

        Refused(refused, Missing("Tools.Run", "parts.UserId", users.Name) + Here);
        await Mcp(
            PlacementRun.Build("Host", PlacementRun.Model + Users + Hosting + body, users),
            "{\"tenantId\":\"" + Id + "\",\"parts\":[]}", "reach");
    }

    [Fact(DisplayName = "[SEC][APIL-199] H1.5 a tool naming a model a route holds next to its own says to rename "
        + "there first")]
    public async Task A_blocked_model_is_renamed_before_a_tool_declares_it()
    {
        var users = Declaring("Accounts", Users);
        const string route = "/api/v1/tenants/{tenantId}/members/{userId}";
        var members = Controller("Members", "tenants/{tenantId}/members", "{userId}", "Guid tenantId, Guid userId");
        var head = PlacementRun.Model + Hosting;

        var refused = PlacementRun.Build("Host", head + members
            + Tools(Open.Replace("open", ""), "Guid userId"), users);

        Assert.Contains(Missing("Tools.Run", "userId", users.Name)
            + Reasonless + $"rename 'userId' in route '{route}', which also names 'tenantId', and then " + Here
            + " and replace it with " + Add, refused.Errors);
        var followed = PlacementRun.Model + Users + Hosting + members.Replace("userId", "memberId")
            + Tools(OnUser, "Guid userId");
        await Mcp(PlacementRun.Build("Host", followed, users), One, "other");
    }
}
