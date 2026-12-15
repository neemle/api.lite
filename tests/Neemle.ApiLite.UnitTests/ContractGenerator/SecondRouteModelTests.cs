using Xunit;
using static Neemle.ApiLite.Tests.RemedyRun;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class SecondRouteModelTests
{
    private const string Nested = "/api/v1/tenants/{tenantId}/members/{userId}";

    private const string Flat = "/api/v1/users/{userId}";

    private const string Never = "so its caller is never asked about that model; ";

    private const string Skip = ", or set SkipResourceGates";

    private const string One = "; a route is asked about one model, so declare only the one this route is about "
        + "and rename the others";

    private const string Declare = "declare the model here with [assembly: ApiLiteModel]";

    private const string Other = ", or, if 'userId' is not that model, rename the route parameter and the action "
        + "parameter bound from it";

    private static string Members(string token) => Controller(
        "Members", "tenants/{tenantId}/members", "{" + token + "}", "Guid tenantId, Guid " + token);

    private static string Accounts(string token, string extra = "") =>
        $"[ApiController(\"users\")] public class Users {{ [Authorize] [Get(\"{{{token}}}\")] "
        + $"public Task<IResult> Get(Guid {token}) => {Ran}; {extra} }}\n";

    private static string Missing(string by, string route, string token) =>
        $"APILITE064: Users.Get: route '{route}' names '{token}', a model assembly {by} declares but this project, "
        + "which generates the call, does not, " + Never;

    private static string Next(string action, string by, string holder) =>
        $"APILITE064: {action}: route '{Nested}' names 'userId', a model {by} declares, next to 'tenantId', a model "
        + $"{holder} declares; a route is asked about one model, so nobody is asked about 'userId'. ";

    private const string Rename = "Rename the route parameter 'userId', and the action parameter bound from it, to a "
        + "name no model declares (the URL does not change), and check access to it in the action";

    [Fact(DisplayName = "[SEC][APIL-199] H1.1 a second model on a nested route is renamed and the first still asked")]
    public async Task A_second_model_next_to_an_own_one_is_renamed()
    {
        var users = Declaring("Accounts", Users);

        var refused = PlacementRun.Build("Host", PlacementRun.Model + Members("userId"), users);

        Refused(refused, Next("Members.Get", "assembly " + users.Name, "this project") + Rename);
        var renamed = PlacementRun.Build("Host", PlacementRun.Model + Members("memberId"), users);
        await Rest(renamed, renamed, "/members/{memberId}", 200, "reach");
    }

    [Theory(DisplayName = "[SEC][APIL-199] H1.2 a second model on a referenced route is renamed there or the "
        + "reference is removed")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_second_model_on_a_referenced_route_is_renamed_there(bool hostDeclares)
    {
        var users = Declaring("Accounts", Users);
        var shop = Declaring("Shop", PlacementRun.Model + Members("userId"));
        PlacementRun.Unit[] declarers = hostDeclares ? [] : [users];
        var head = hostDeclares ? Users : "";

        var refused = PlacementRun.Build("Host", head, [shop, .. declarers]);

        var by = hostDeclares ? "this project" : "assembly " + users.Name;
        Refused(refused, Next($"Members.Get (assembly {shop.Name})", by, "assembly " + shop.Name)
            + $"Rename the parameter in {shop.Name}, or remove the reference to {shop.Name}");
        var renamed = Declaring("Shop", PlacementRun.Model + Members("memberId"));
        await Rest(PlacementRun.Build("Host", head, [renamed, .. declarers]), renamed, "/members/{memberId}", 200,
            "reach");
        Clean(PlacementRun.Build("Host", head, declarers));
    }

    [Fact(DisplayName = "[SEC][APIL-199] H1.3 a route naming a referenced model is declared, renamed or skipped")]
    public async Task A_referenced_model_on_an_own_route_is_declared_renamed_or_skipped()
    {
        var users = Declaring("Accounts", Users);

        var refused = PlacementRun.Build("Host", PlacementRun.Model + Accounts("userId"), users);

        Refused(refused, Missing(users.Name, Flat, "userId") + Declare + Other + Skip);
        var declared = PlacementRun.Build("Host", PlacementRun.Model + Users + Accounts("userId"), users);
        await Rest(declared, declared, Flat, 403, "other");
        var renamed = PlacementRun.Build("Host", PlacementRun.Model + Accounts("memberId"), users);
        await Rest(renamed, renamed, "/users/{memberId}", 200, "");
        var skipped = PlacementRun.Build("Host", PlacementRun.Model + Accounts("userId").Replace(
            "ApiController(\"users\")", "ApiController(\"users\", SkipResourceGates = true)"), users);
        await Rest(skipped, skipped, Flat, 200, "");
    }

    [Theory(DisplayName = "[SEC][APIL-199] H1.3 SkipResourceGates is offered only where it drops no question of the "
        + "class")]
    [InlineData("[Authorize] [Get(\"of/{tenantId}\")] public Task<IResult> Of(Guid tenantId) => " + Ran + ";", "")]
    [InlineData(Tool + "[McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = \"tenantId\")] [Authorize] "
        + "public Task<Outcome<Thing>> Held(Guid tenantId) => " + Done + ";", "")]
    [InlineData(Tool + "[McpAccess(McpAccessClass.Unscoped, Reason = \"open\")] [Authorize] "
        + "public Task<Outcome<Thing>> Held(Guid other) => " + Done + ";", Skip)]
    public void Skipping_is_not_offered_beside_another_question(string sibling, string clause)
    {
        var users = Declaring("Accounts", Users);

        var refused = PlacementRun.Build(
            "Host", PlacementRun.Model + Hosting + Accounts("userId", sibling), users);

        Refused(refused, Missing(users.Name, Flat, "userId") + Declare + Other + clause);
    }

    [Fact(DisplayName = "[SEC][APIL-199] H1.3 of two referenced models on one route one is declared and the other "
        + "renamed")]
    public async Task Two_referenced_models_on_one_route_are_one_declared_one_renamed()
    {
        var users = Declaring("Accounts", Users);
        var roles = Declaring("Rights", Roles);
        const string route = "/api/v1/users/{userId}/roles/{roleId}";
        var both = Controller("Users", "users", "{userId}/roles/{roleId}", "Guid userId, Guid roleId");

        var refused = PlacementRun.Build("Host", both, users, roles);

        Refused(refused,
            Missing(users.Name, route, "userId") + Declare + Other + Skip + One,
            Missing(roles.Name, route, "roleId") + Declare + Other.Replace("userId", "roleId") + Skip + One);
        var followed = PlacementRun.Build(
            "Host", Users + Controller("Users", "users", "{userId}/roles/{grant}", "Guid userId, Guid grant"),
            users, roles);
        await Rest(followed, followed, "/roles/{grant}", 403, "other");
    }

    [Fact(DisplayName = "[SEC][APIL-199] H1.5 a model another route holds next to its own is renamed there before it "
        + "is declared")]
    public async Task A_blocked_model_is_renamed_on_the_other_route_first()
    {
        var users = Declaring("Accounts", Users);

        var refused = PlacementRun.Build(
            "Host", PlacementRun.Model + Accounts("userId") + Members("userId"), users);

        var blocked = $"rename 'userId' in route '{Nested}', which also names 'tenantId', and then ";
        Refused(refused,
            Missing(users.Name, Flat, "userId") + blocked + Declare + Other + Skip,
            Next("Members.Get", "assembly " + users.Name, "this project") + Rename);
        var followed = PlacementRun.Build(
            "Host", PlacementRun.Model + Users + Accounts("userId") + Members("memberId"), users);
        await Rest(followed, followed, Flat, 403, "other");
        await Rest(followed, followed, "/members/{memberId}", 200, "reach");
    }

    [Fact(DisplayName = "[SEC][APIL-199] H1.4 a referenced route is declared there or the reference is removed")]
    public async Task A_referenced_route_is_declared_there_or_dropped()
    {
        var shop = Declaring("Shop", Accounts("userId"));

        var refused = PlacementRun.Build("Host", Users, shop);

        Refused(refused, Theirs(shop.Name, Flat, "userId"));
        var declaring = Declaring("Shop", Users + Accounts("userId"));
        await Rest(PlacementRun.Build("Host", Users, declaring), declaring, Flat, 403, "other");
        Clean(PlacementRun.Build("Host", Users));
    }

    [Fact(DisplayName = "[SEC][APIL-199] H1.4 of two models on a referenced route one is declared there")]
    public void Two_models_on_a_referenced_route_say_to_declare_one()
    {
        var shop = Declaring("Shop", Controller(
            "Users", "users", "{userId}/roles/{roleId}", "Guid userId, Guid roleId"));

        var refused = PlacementRun.Build("Host", Users + Roles, shop);

        const string route = "/api/v1/users/{userId}/roles/{roleId}";
        Refused(refused,
            Theirs(shop.Name, route, "userId") + One + " in " + shop.Name,
            Theirs(shop.Name, route, "roleId") + One + " in " + shop.Name);
        var followed = Declaring("Shop", Users + Controller(
            "Users", "users", "{userId}/roles/{grant}", "Guid userId, Guid grant"));
        Clean(PlacementRun.Build("Host", Users + Roles, followed));
    }

    private static string Theirs(string shop, string route, string token) =>
        $"APILITE064: Users.Get (assembly {shop}): route '{route}' names '{token}', a model this project declares, "
        + $"but assembly {shop} generates the endpoint without it, " + Never
        + $"declare the model in {shop} with [assembly: ApiLiteModel], or remove the reference to {shop}";

    [Fact(DisplayName = "[SEC][APIL-199] H1.7 APILITE002 is followed by keeping one model and renaming the rest")]
    public async Task A_route_of_two_own_models_keeps_one()
    {
        var refused = PlacementRun.Build("Host", PlacementRun.Model + Users + Members("userId"));

        Refused(refused,
            $"APILITE002: Route '{Nested}' names more than one declared model route token; a route is asked about "
            + "one model. Keep the one this route is about (a child model rather than its parent, which is found "
            + "through ParentOf) and rename every other route parameter, with the action parameter bound from it, "
            + "to a name no model declares; ApiLite asks nothing about a renamed value, so check it in the action. "
            + "An [McpAccess] that names a renamed parameter keeps its Model and takes the new name as its Arg or "
            + "IdArg.");
        var followed = PlacementRun.Build("Host", PlacementRun.Model + Users + Controller(
            "Members", "tenants/{group}/members", "{userId}", "Guid group, Guid userId"));
        await Rest(followed, followed, "/members/{userId}", 403, "other");
    }
}
