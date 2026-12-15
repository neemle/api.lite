using Xunit;
using static Neemle.ApiLite.Tests.RemedyRun;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class FollowedRouteRemedyTests
{
    private const string Tenants = PlacementRun.Model + PlacementRun.Gates;

    private const string Signed = "[Authorize] ";

    private const string Secrets = "/api/v1/admin/secrets";

    private static readonly Lazy<PlacementRun.Unit> Other =
        new(() => Clean(PlacementRun.Library("Users", Users)));

    private static string Action(string head, string route, string attributes, string parameters) =>
        $"[ApiController(\"{head}\")] public class C {{ {attributes}[Get(\"{route}\")] "
        + $"public Task<IResult> X({parameters}) => {Ran}; }}\n";

    private static string Wiped(string carrier, string attributes = "") =>
        "[ApiController(\"things\")] public class Things { " + attributes + "[Post(\"wipe\")] "
        + $"public Task<IResult> Wipe({carrier} body) => {Ran}; }}\n";

    private static string Bound(string type, string remedy) =>
        $"APILITE063: Things.Wipe: the gate attribute [Authorize] is never asked: it is on {type}, a type this call "
        + "binds from the request, and [Authorize] is read from the action or tool method and its class only; "
        + remedy;

    [Fact(DisplayName = "[SEC][APIL-199] F3 a bound type that serves its own action is never offered for removal")]
    public async Task A_bound_type_that_serves_an_action()
    {
        const string admin = "[Authorize] [ApiController(\"admin\")] public class Admin { public string? Name { get; "
            + "set; } [Get(\"secrets\")] public Task<IResult> Secrets() => " + Ran + "; }\n";

        Refused(PlacementRun.Build("Host", admin + Wiped("Admin")), Bound("Admin",
            "put [Authorize] on the action or its controller, or bind a type that does not carry it"));
        var guarded = PlacementRun.Build("Host", admin + Wiped("Admin", Signed));
        await Anonymous(guarded, "/things/wipe", 401);
        await Anonymous(guarded, Secrets, 401);
        var split = "public sealed record Wiping(string Name);\n" + admin + Wiped("Wiping");
        await Anonymous(PlacementRun.Build("Host", split), Secrets, 401);
    }

    [Fact(DisplayName = "[SEC][APIL-199] a library that binds a guarded type is told where [Authorize] goes")]
    public async Task A_library_call_that_binds_a_guarded_type()
    {
        const string wipe = "[Authorize] public sealed record Wiping(string Name);\n";
        var shop = Clean(PlacementRun.Build("Shop", wipe + Wiped("Wiping", Signed)));
        Clean(PlacementRun.Build("Host", "", shop));
        var open = PlacementRun.Library("Contracts", wipe);
        var refused = PlacementRun.Build("Host", Wiped("Wiping"), open);

        Refused(refused, Bound("Wiping",
            "put [Authorize] on the action or its controller, or remove it from Wiping"));
        await Anonymous(PlacementRun.Build("Host", Wiped("Wiping", Signed), open), "/things/wipe", 401);
    }

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 keeps the attribute of a declaration that is itself served")]
    [InlineData("[K.Keep] ", "d/{tenantId}", "Keep", "the served method carries no gate of its own; put one on it")]
    [InlineData("", "d", "Authorize", "it is on an overridden, implemented or overriding declaration, and the served "
        + "method does not carry it; put it on that method")]
    public async Task A_served_declaration_behind_an_override(
        string gate, string prefix, string reported, string why)
    {
        var source = Tenants + "[ApiController(\"b/{tenantId}\")] public class B { " + Signed + gate + "[Get(\"x\")] "
            + "public virtual Task<IResult> X(Guid tenantId) => " + Ran + "; }\n"
            + "[ApiController(\"" + prefix + "\")] public class D : B { {0}[Get(\"y\")] "
            + "public override Task<IResult> X(Guid tenantId) => " + Ran + "; }\n";
        var own = gate.Length > 0 ? Signed : "";

        var refused = PlacementRun.Build("Host", source.Replace("{0}", own, StringComparison.Ordinal));

        Refused(refused, $"APILITE063: D.X: the gate attribute [{reported}] is never asked: {why}; or, if this "
            + "method is meant to be public, declare it with 'new' instead of 'override'");
        var followed = PlacementRun.Build("Host", source.Replace("{0}", Signed + gate, StringComparison.Ordinal));
        await Rest(followed, followed, "/b/{tenantId}/x", gate.Length > 0 ? 403 : 200,
            gate.Length > 0 ? "keep" : "reach");
    }

    [Fact(DisplayName = "[SEC][APIL-199] a public route of this project is told to add [Authorize] with the model")]
    public async Task A_public_route_of_this_project()
    {
        const string route = "/users/{userId}";
        var written = Action("users", "{userId}", "", "Guid userId");

        Refused(PlacementRun.Build("Host", written, Other.Value),
            $"APILITE064: C.X: route '/api/v1/users/{{userId}}' names 'userId', a model assembly {Other.Value.Name} "
            + "declares but this project, which generates the call, does not, so its caller is never asked about "
            + "that model; declare the model here with [assembly: ApiLiteModel] and add [Authorize] to the action, "
            + "or, if 'userId' is not that model, rename the route parameter and the action parameter bound from "
            + "it, or set SkipResourceGates");
        var followed = PlacementRun.Build(
            "Host", Users + Action("users", "{userId}", Signed, "Guid userId"), Other.Value);
        await Rest(followed, followed, route, 403, "other");
    }

    [Fact(DisplayName = "[SEC][APIL-199] a public route of a library is told to add [Authorize] there with the model")]
    public async Task A_public_route_of_a_library()
    {
        var shop = Clean(PlacementRun.Build("Shop", Action("users", "{userId}", "", "Guid userId")));
        var carrier = $"C.X (assembly {shop.Name})";

        Assert.Contains($"APILITE064: {carrier}: route '/api/v1/users/{{userId}}' names 'userId', a model assembly "
            + $"{Other.Value.Name} declares, but assembly {shop.Name} generates the endpoint without it, so its "
            + $"caller is never asked about that model; declare the model in {shop.Name} with [assembly: "
            + $"ApiLiteModel] and add [Authorize] to the action there, or remove the reference to {shop.Name}",
            PlacementRun.Build("Host", "", shop, Other.Value).Errors);
        var followed = Clean(PlacementRun.Build(
            "Shop", Users + Action("users", "{userId}", Signed, "Guid userId")));
        await Rest(PlacementRun.Build("Host", "", followed, Other.Value), followed, "/users/{userId}", 403, "other");
    }

    [Fact(DisplayName = "[SEC][APIL-199] a public library route with a gate it does not declare is told to add "
        + "[Authorize] there")]
    public async Task A_public_library_route_with_an_undeclared_gate()
    {
        var written = Action("tenants/{tenantId}", "x", "[K.Keep] ", "Guid tenantId");
        var shop = Clean(PlacementRun.Build("Shop", written));

        Assert.Contains($"APILITE063: C.X (assembly {shop.Name}): the gate attribute [Keep] is never asked: assembly "
            + $"{shop.Name} generates the endpoint and does not declare it with [assembly: ApiLiteGate]; declare the "
            + $"model and the gate there and give the action [Authorize], or remove the reference to {shop.Name}",
            PlacementRun.Build("Host", Tenants, shop).Errors);
        var followed = Clean(PlacementRun.Build(
            "Shop", Tenants + Action("tenants/{tenantId}", "x", Signed + "[K.Keep] ", "Guid tenantId")));
        await Rest(PlacementRun.Build("Host", Tenants, followed), followed, "/tenants/{tenantId}/x", 403, "keep");
    }

    [Fact(DisplayName = "[SEC][APIL-199] a gate declared elsewhere on a route without its model is told to name it")]
    public async Task A_gate_declared_elsewhere_on_a_route_without_its_model()
    {
        var models = Clean(PlacementRun.Library("Shop", Tenants));
        var written = PlacementRun.Model + Action("things", "x", Signed + "[K.Keep] ", "");

        Refused(PlacementRun.Build("Host", written, models),
            $"APILITE063: C.X: the gate attribute [Keep] is never asked: assembly {models.Name} declares it with "
            + "[assembly: ApiLiteGate] but this project, which generates the call, does not; declare the model and "
            + "the gate here and give the action a route that names 'tenantId'");
        var followed = PlacementRun.Build(
            "Host", Tenants + Action("things/{tenantId}", "x", Signed + "[K.Keep] ", "Guid tenantId"), models);
        await Rest(followed, followed, "/things/{tenantId}/x", 403, "keep");
    }

    [Fact(DisplayName = "[SEC][APIL-199] a public library tool that binds a guarded type says where [Authorize] "
        + "goes")]
    public void A_library_tool_that_binds_a_guarded_type()
    {
        const string source = "[Authorize] public sealed record Wiping(string Name);\n"
            + "public class Tools { " + Tool + "{0}public Task<Outcome<Thing>> Run(Wiping body) => " + Done + "; }\n";
        var shop = Clean(PlacementRun.Library("Shop", source.Replace("{0}", "")));

        Refused(PlacementRun.Build("Host", Hosting, shop),
            $"APILITE063: Tools.Run (assembly {shop.Name}): the gate attribute [Authorize] is never asked: it is on "
            + "Wiping, a type this call binds from the request, and [Authorize] is read from the action or tool "
            + $"method and its class only; put [Authorize] on the method or its class in {shop.Name}, or remove the "
            + $"reference to {shop.Name}");
        var followed = Clean(PlacementRun.Library("Shop", source.Replace("{0}", "[Authorize] ")));
        Clean(PlacementRun.Build("Host", Hosting, followed));
    }

    [Fact(DisplayName = "[SEC][APIL-199] a permission route that needs a model is not offered SkipResourceGates")]
    public void A_permission_route_is_not_offered_the_skip()
    {
        var written = Action("users", "{userId}", "[RequirePermission(\"p\")] ", "Guid userId");

        var refused = PlacementRun.Build("Host", Tenants + written, Other.Value);

        var message = Assert.Single(refused.Errors, e => e.StartsWith("APILITE064", StringComparison.Ordinal));
        Assert.EndsWith("rename the route parameter and the action parameter bound from it", message);
        var followed = Action("users", "{userId}", "[RequirePermission(\"p\")] ", "Guid userId");
        Clean(PlacementRun.Build("Host", Tenants + Users + followed, Other.Value));
    }

    [Fact(DisplayName = "[SEC][APIL-199] APILITE002 says what the tool's access does with a renamed parameter")]
    public async Task A_renamed_parameter_of_a_tool()
    {
        const string members = "[assembly: ApiLiteModel(\"memberId\", typeof(Guid), typeof(K.Access), "
            + "Reach = \"Other\")]\n";
        var source = PlacementRun.Model + members + Hosting + "[ApiController(\"t/{tenantId}\")] public class C { "
            + "[Get(\"{memberId}\")] " + Tool + "[McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = "
            + "\"{0}\")] [Authorize] public Task<Outcome<Thing>> Run(Guid {0}, Guid memberId) => " + Done + "; }\n";
        var written = source.Replace("{0}", "tenantId", StringComparison.Ordinal);

        var refused = PlacementRun.Build("Host", written);

        Assert.Equal(
            "APILITE002: Route '/api/v1/t/{tenantId}/{memberId}' names more than one declared model route token; a "
            + "route is asked about one model. Keep the one this route is about (a child model rather than its "
            + "parent, which is found through ParentOf) and rename every other route parameter, with the action "
            + "parameter bound from it, to a name no model declares; ApiLite asks nothing about a renamed value, "
            + "so check it in the action. An [McpAccess] that names a renamed parameter keeps its Model and takes "
            + "the new name as its Arg or IdArg.", Assert.Single(refused.Errors));
        var renamed = source.Replace("{0}", "team", StringComparison.Ordinal)
            .Replace("t/{tenantId}", "t/{team}", StringComparison.Ordinal);
        await Mcp(PlacementRun.Build("Host", renamed), "{\"team\":\"" + Id + "\",\"memberId\":\"" + Id + "\"}",
            "reach");
    }
}
