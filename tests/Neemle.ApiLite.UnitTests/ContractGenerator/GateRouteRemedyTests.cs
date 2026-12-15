using Xunit;
using static Neemle.ApiLite.Tests.RemedyRun;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class GateRouteRemedyTests
{
    private const string Tenants = PlacementRun.Model + PlacementRun.Gates;

    private const string Signed = "[Authorize] ";

    private const string Gate = "[K.Keep] ";

    private const string Projects = "[assembly: ApiLiteModel(\"projectId\", typeof(Guid), typeof(K.Access), "
        + "Reach = \"Reach\", Parent = \"tenantId\", ParentOf = \"TenantOf\")]\n";

    private const string Own = "/api/v1/tenants/{tenantId}/own";

    private static readonly Lazy<PlacementRun.Unit> Declaring =
        new(() => Clean(PlacementRun.Library("Shop", Tenants)));

    private static string Controller(string name, string prefix, string route, string checks, string parameters,
        string options = "") =>
        $"[ApiController(\"{prefix}\"{options})] public class {name} {{ {Signed}{checks}[Get(\"{route}\")] "
        + $"public Task<IResult> Get({parameters}) => {Ran}; }}\n";

    private static string Moved =>
        Controller("Own", "tenants/{tenantId}", "own", Gate, "Guid tenantId");

    private static string Here(string carrier, string rest) =>
        $"APILITE063: {carrier}: the gate attribute [Keep] is never asked: assembly {Declaring.Value.Name} declares "
        + "it with [assembly: ApiLiteGate] but this project, which generates the call, does not; " + rest;

    private static string Cannot(string why, string remedy) =>
        $"this action cannot ask it, because {why}, so {remedy}";

    private static string Held(string token) =>
        $"its route names '{token}', a declared model, and a route is asked about one model";

    private static string Elsewhere(string place = "here", string rename = "") =>
        $"remove the gate from this action, or declare the model and the gate {place}{rename} and put the gate on an "
        + "action of its own that has [Authorize], no SkipResourceGates and a route naming 'tenantId' and no other "
        + "declared model";

    private static PlacementRun.Unit Host(string declarations, string types) =>
        PlacementRun.Build("Host", declarations + types, Declaring.Value);

    private static async Task Asks(PlacementRun.Unit host, string route, int status, string asked) =>
        await Rest(host, host, route, status, asked);

    [Theory(DisplayName = "[SEC][APIL-199] N1 a gate on a route that names another model is removed or moved, and "
        + "the route keeps its own check")]
    [InlineData(Users, "userId", 403, "other")]
    [InlineData(PlacementRun.Model + Projects, "projectId", 200, "reach,parent")]
    public async Task A_route_that_names_another_model(string models, string token, int status, string asked)
    {
        var route = "/api/v1/x/{" + token + "}";
        var action = Controller("C", "x", "{" + token + "}", Gate, "Guid " + token);

        var refused = Host(models, action);

        Refused(refused, Here("C.Get", Cannot(Held(token), Elsewhere())));
        var removed = Controller("C", "x", "{" + token + "}", "", "Guid " + token);
        await Asks(Host(models, removed), route, status, asked);
        var declared = token == "userId" ? models + Tenants : Tenants + Projects;
        var moved = Host(declared, removed + Moved);
        await Asks(moved, route, status, asked);
        await Asks(moved, Own, 403, "keep");
    }

    [Fact(DisplayName = "[SEC][APIL-199] N1 a child's gate says to rename its parent where the route already asks "
        + "another model")]
    public async Task A_child_gate_beside_an_unrelated_model()
    {
        const string gated = "[assembly: ApiLiteGate(typeof(K.OtherAttribute), Model = \"projectId\", "
            + "Method = \"Other\")]\n";
        const string both = "tenants/{tenantId}/users/{userId}";
        var rules = Clean(PlacementRun.Library("Shop", PlacementRun.Model + Projects + gated));
        var action = Controller("C", both, "x", "[K.Other] ", "Guid tenantId, Guid userId");

        var refused = PlacementRun.Build("Host", Users + action, rules);

        Assert.Contains($"APILITE063: C.Get: the gate attribute [Other] is never asked: assembly {rules.Name} "
            + "declares it with [assembly: ApiLiteGate] but this project, which generates the call, does not; "
            + Cannot(Held("userId"), "remove the gate from this action, or declare the model and the gate here, "
            + "rename 'tenantId' in this route and put the gate on an action of its own that has [Authorize], no "
            + "SkipResourceGates and a route naming 'projectId' and no other declared model"), refused.Errors);
        var moved = PlacementRun.Build("Host", Users + PlacementRun.Model + Projects + gated
            + Controller("C", "tenants/{orgKey}/users/{userId}", "x", "", "Guid orgKey, Guid userId")
            + Controller("Own", "projects/{projectId}", "own", "[K.Other] ", "Guid projectId"), rules);
        await Asks(moved, "/api/v1/tenants/{orgKey}/users/{userId}/x", 403, "other");
        await Asks(moved, "/api/v1/projects/{projectId}/own", 403, "other");
    }

    [Theory(DisplayName = "[SEC][APIL-199] N1 a child's gate on a route with its parent keeps the child and says what "
        + "else the route then needs")]
    [InlineData("[Authorize] ", "")]
    [InlineData("", ", add [Authorize] to this action")]
    public async Task A_child_gate_on_a_route_with_its_parent(string signed, string needs)
    {
        const string gated = "[assembly: ApiLiteGate(typeof(K.OtherAttribute), Model = \"projectId\", "
            + "Method = \"Other\")]\n";
        var rules = Clean(PlacementRun.Library("Shop", PlacementRun.Model + Projects + gated));
        const string written = "[ApiController(\"x\")] public class C { {0}{1}[Get(\"tenants/{tenantId}/projects/"
            + "{projectId}\")] public Task<IResult> Get(Guid tenantId, Guid projectId) => " + Ran + "; }\n";

        var refused = PlacementRun.Build(
            "Host", written.Replace("{0}", signed).Replace("{1}", "[K.Other] "), rules);

        Assert.Contains($"APILITE063: C.Get: the gate attribute [Other] is never asked: assembly {rules.Name} "
            + "declares it with [assembly: ApiLiteGate] but this project, which generates the call, does not; "
            + Cannot(Held("tenantId"), "remove the gate from this action, or declare the model and the gate here, "
            + "rename 'tenantId' in this route" + needs + " and put the gate on an action of its own that has "
            + "[Authorize], no SkipResourceGates and a route naming 'projectId' and no other declared model"),
            refused.Errors);
        var followed = written.Replace("{0}", Signed).Replace("{1}", "")
            .Replace("tenantId", "orgKey", StringComparison.Ordinal);
        var moved = PlacementRun.Build("Host", PlacementRun.Model + Projects + gated + followed
            + Controller("Own", "projects/{projectId}", "own", "[K.Other] ", "Guid projectId"), rules);
        await Asks(moved, "/api/v1/x/tenants/{orgKey}/projects/{projectId}", 200, "reach,parent");
        await Asks(moved, "/api/v1/projects/{projectId}/own", 403, "other");
    }

    [Fact(DisplayName = "[SEC][APIL-199] N1 a model only a reference declares on the route is not traded for the "
        + "gate")]
    public async Task A_route_that_names_a_model_of_a_reference()
    {
        const string route = "/api/v1/x/{userId}";
        var users = Clean(PlacementRun.Library("Accounts", Users));
        var action = Controller("C", "x", "{userId}", Gate, "Guid userId");

        var refused = PlacementRun.Build("Host", action, Declaring.Value, users);

        Assert.Contains(Here("C.Get", Cannot(Held("userId"), Elsewhere())), refused.Errors);
        var removed = Controller("C", "x", "{userId}", "", "Guid userId");
        var moved = PlacementRun.Build("Host", Users + Tenants + removed + Moved, Declaring.Value, users);
        await Asks(moved, route, 403, "other");
        await Asks(moved, Own, 403, "keep");
    }

    [Theory(DisplayName = "[SEC][APIL-199] N1 a method served both ways, whose gate nothing asks yet, loses it or "
        + "gives the tool a method of its own")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_own_method_served_both_ways(bool removes)
    {
        const string route = "/api/v1/x/{userId}";
        var arguments = "{\"" + (removes ? "userId" : "tenantId") + "\":\"" + Id + "\"}";
        const string access = "[McpAccess(McpAccessClass.Bound, Model = \"userId\", Arg = \"userId\")] ";
        const string tenant = "[McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = \"tenantId\")] ";
        var both = "[ApiController(\"x\")] public class C { " + Tool + access + Signed + Gate + "[Get(\"{userId}\")] "
            + "public Task<Outcome<Thing>> Run(Guid userId) => " + Done + "; }\n";

        var refused = Host(Users + Hosting, both);

        Assert.Contains($"APILITE063: C.Run: the gate attribute [Keep] is never asked: assembly {Declaring.Value.Name} "
            + "declares it with [assembly: ApiLiteGate] but this project, which generates the call, does not; "
            + Cannot(Held("userId"), "remove the gate from this action, or declare the model and the gate here, serve "
            + "the tool from a method of its own that keeps the gate, and remove it from this action"),
            refused.Errors);
        var removed = both.Replace(Gate, "", StringComparison.Ordinal);
        var split = "[ApiController(\"x\")] public class C { " + Signed + "[Get(\"{userId}\")] "
            + "public Task<Outcome<Thing>> Get(Guid userId) => " + Done + "; }\n"
            + "public class Tools { " + Tool + tenant + Signed + Gate
            + "public Task<Outcome<Thing>> Run(Guid tenantId) => " + Done + "; }\n";
        var followed = removes ? Host(Users + Hosting, removed) : Host(Users + Tenants + Hosting, split);
        await Mcp(followed, arguments, removes ? "other" : "keep");
        await Rest(followed, followed, route, 403, "other");
    }

    [Fact(DisplayName = "[SEC][APIL-199] N1 a route that names the gate's model and another is renamed where the "
        + "gate moves away")]
    public async Task A_route_that_names_both_models()
    {
        const string both = "tenants/{tenantId}/users/{userId}";
        var action = Controller("C", both, "x", Gate, "Guid tenantId, Guid userId");

        var refused = Host(Users, action);

        Assert.Contains(
            Here("C.Get", Cannot(Held("userId"), Elsewhere(rename: ", rename 'tenantId' in this route"))),
            refused.Errors);
        var renamed = Controller("C", "tenants/{orgKey}/users/{userId}", "x", "", "Guid orgKey, Guid userId");
        var moved = Host(Users + Tenants, renamed + Moved);
        await Asks(moved, "/api/v1/tenants/{orgKey}/users/{userId}/x", 403, "other");
        await Asks(moved, Own, 403, "keep");
    }

    [Fact(DisplayName = "[SEC][APIL-199] N1 a library's endpoint that names another of its models is told the same")]
    public async Task A_library_endpoint_that_names_another_model()
    {
        const string route = "/api/v1/x/{userId}";
        var action = Controller("C", "x", "{userId}", Gate, "Guid userId");
        var rules = Declaring.Value;
        var shop = Clean(PlacementRun.Build("Shop", Users + action));

        var refused = PlacementRun.Build("Host", Tenants, shop, rules);

        Refused(refused, $"APILITE063: C.Get (assembly {shop.Name}): the gate attribute [Keep] is never asked: "
            + $"assembly {shop.Name} generates the endpoint and does not declare it with [assembly: ApiLiteGate]; "
            + Cannot(Held("userId"), Elsewhere("there")) + $", or remove the reference to {shop.Name}");
        var removed = Controller("C", "x", "{userId}", "", "Guid userId");
        var followed = Clean(PlacementRun.Build("Shop", Users + removed));
        await Rest(PlacementRun.Build("Host", Tenants, followed, rules), followed, route, 403, "other");
        var split = Clean(PlacementRun.Build("Shop", Users + Tenants + removed + Moved));
        await Rest(PlacementRun.Build("Host", Tenants, split, rules), split, Own, 403, "keep");
        await Rest(PlacementRun.Build("Host", Tenants, split, rules), split, route, 403, "other");
    }

    [Fact(DisplayName = "[SEC][APIL-199] N1 a second gate on an action is removed or moved to its own action")]
    public async Task A_second_gate_on_an_action()
    {
        const string route = "/api/v1/tenants/{tenantId}/x";
        var action = Controller("C", "tenants/{tenantId}", "x", Gate + "[K.Other] ", "Guid tenantId");

        var refused = Host(PlacementRun.Model, action);

        const string why = "it carries more than one gate, and an action is asked one";
        Refused(refused, Here("C.Get", Cannot(why, Elsewhere())),
            Here("C.Get", Cannot(why, Elsewhere())).Replace("[Keep]", "[Other]", StringComparison.Ordinal));
        var one = Host(Tenants, Controller("C", "tenants/{tenantId}", "x", Gate, "Guid tenantId"));
        await Asks(one, route, 403, "keep");
        var split = Host(Tenants, Controller("C", "tenants/{tenantId}", "x", "", "Guid tenantId") + Moved
            + Controller("Too", "tenants/{tenantId}", "too", "[K.Other] ", "Guid tenantId"));
        await Asks(split, route, 200, "reach");
        await Asks(split, Own, 403, "keep");
        await Asks(split, "/api/v1/tenants/{tenantId}/too", 403, "other");
    }

    [Fact(DisplayName = "[SEC][APIL-199] N1 a public route that already names a model is told to add [Authorize] "
        + "with the move")]
    public async Task A_public_route_that_names_another_model()
    {
        const string route = "/api/v1/x/{userId}";
        var written = "[ApiController(\"x\")] public class C { " + Gate + "[Get(\"{userId}\")] "
            + "public Task<IResult> Get(Guid userId) => " + Ran + "; }\n";

        var refused = Host(Users, written);

        Assert.Contains(Here("C.Get", Cannot(Held("userId"), Elsewhere(rename: ", add [Authorize] to this action"))),
            refused.Errors);
        var followed = Controller("C", "x", "{userId}", "", "Guid userId");
        await Asks(Host(Users + Tenants, followed + Moved), route, 403, "other");
    }

    [Fact(DisplayName = "[SEC][APIL-199] N1 a public action with two gates on a route that names no model loses them "
        + "and still builds")]
    public async Task A_public_action_with_two_gates()
    {
        const string written = "[ApiController(\"x\")] public class C { {0}[Get(\"y\")] public Task<IResult> Get() => "
            + Ran + "; }\n";

        var refused = Host(PlacementRun.Model, written.Replace("{0}", Gate + "[K.Other] "));

        const string why = "it carries more than one gate, and an action is asked one";
        Refused(refused, Here("C.Get", Cannot(why, Elsewhere())),
            Here("C.Get", Cannot(why, Elsewhere())).Replace("[Keep]", "[Other]", StringComparison.Ordinal));
        await Asks(Host(Tenants, written.Replace("{0}", "") + Moved), Own, 403, "keep");
    }

    [Fact(DisplayName = "[SEC][APIL-199] N1 where the host already asks the gate over MCP, the tool keeps it on a "
        + "method of its own")]
    public async Task A_library_method_whose_tool_already_asks_the_gate()
    {
        const string access = "[McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = \"tenantId\")] ";
        const string route = "/api/v1/x/{userId}";
        var both = "[ApiController(\"x\")] public class C { " + Tool + access + Signed + Gate + "[Get(\"{userId}\")] "
            + "public Task<Outcome<Thing>> Run(Guid userId, Guid tenantId) => " + Done + "; }\n";
        var shop = Clean(PlacementRun.Build("Shop", Users + both));
        var head = Users + Tenants + Hosting;

        var refused = PlacementRun.Build("Host", head, shop, Declaring.Value);

        Assert.Contains($"APILITE063: C.Run (assembly {shop.Name}): the gate attribute [Keep] is never asked: "
            + $"assembly {shop.Name} generates the endpoint and does not declare it with [assembly: ApiLiteGate]; "
            + Cannot(Held("userId"), "declare the model and the gate there, serve the tool from a method of "
            + $"its own that keeps the gate, and remove it from this action, or remove the reference to {shop.Name}"),
            refused.Errors);
        var split = "[ApiController(\"x\")] public class C { " + Signed + "[Get(\"{userId}\")] "
            + "public Task<Outcome<Thing>> Get(Guid userId) => " + Done + "; }\n"
            + "public class Tools { " + Tool + access + Signed + Gate
            + "public Task<Outcome<Thing>> Run(Guid tenantId) => " + Done + "; }\n";
        var followed = Clean(PlacementRun.Build("Shop", Users + Tenants + split));
        var host = PlacementRun.Build("Host", head, followed, Declaring.Value);
        await Mcp(host, "{\"tenantId\":\"" + Id + "\"}", "keep");
        await Rest(host, followed, route, 403, "other");
    }

    [Theory(DisplayName = "[SEC][APIL-199] on a controller that skips resource gates the remedy removes the skip")]
    [InlineData("tenants/{tenantId}", "", "")]
    [InlineData("x", "Guid tenantId", " and give the action a route that names 'tenantId'")]
    public async Task A_gate_on_a_skipping_controller(string prefix, string query, string needs)
    {
        var parameters = query.Length > 0 ? query : "Guid tenantId";
        var action = Controller("C", prefix, "y", Gate, parameters, ", SkipResourceGates = true");

        var refused = Host(PlacementRun.Model, action);

        Refused(refused, Here("C.Get", "declare the model and the gate here" + needs
            + ", and remove SkipResourceGates from its controller"));
        await Asks(Host(Tenants, Controller("C", "tenants/{tenantId}", "y", Gate, "Guid tenantId")),
            "/api/v1/tenants/{tenantId}/y", 403, "keep");
    }
}
