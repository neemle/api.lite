using Xunit;
using static Neemle.ApiLite.Tests.RemedyRun;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class RecordServedTests
{
    private const string Head = PlacementRun.Model + PlacementRun.Gates;

    private const string Route = "/api/v1/t/{tenantId}/x";

    private const string Arguments = "{\"tenantId\":\"" + Id + "\"}";

    private const string Bound = "[McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = \"tenantId\")] ";

    private static string Served(string checks) =>
        "[ApiController(\"t/{tenantId}\")] public record C { [Get(\"x\")] " + Tool + Bound + checks
        + "public Task<Outcome<Thing>> Run(Guid tenantId) => " + Done + "; }\n";

    private static string Mapped(string kind, string head, string checks, string parameters = "Guid tenantId") =>
        head + "[ApiController(\"t/{tenantId}\")] public " + kind + " R { " + checks + "[Get(\"x\")] "
        + "public Task<IResult> X(" + parameters + ") => " + Ran + "; }\n";

    private static string Unserved(string carrier, string gate, string why) =>
        $"APILITE063: {carrier}: the gate attribute [{gate}] is never asked: {why}";

    private const string Method = "it is not on an action or tool the generator serves, because R is a record and "
        + "the routes of a record are not mapped; declare R as a class with [Authorize], which maps every action it "
        + "declares, or remove this one";

    [Theory(DisplayName = "[SEC][APIL-199] F1 a record method served as a tool keeps its gate or permission, and "
        + "the tool asks it")]
    [InlineData("[Authorize] [K.Keep] ", "keep")]
    [InlineData("[RequirePermission(\"p\")] ", "reach,permission:p")]
    public async Task A_record_tool_is_served(string checks, string asked)
    {
        await Mcp(PlacementRun.Build("Host", Head + Hosting + Served(checks)), Arguments, asked);
        var generated = Clean(PlacementRun.Build("Shop", Served(checks)));
        await Mcp(PlacementRun.Build("Host", Head + Hosting, generated), Arguments, asked);
        var plain = Clean(PlacementRun.Library("Shop", Served(checks)));
        await Mcp(PlacementRun.Build("Host", Head + Hosting, plain), Arguments, asked);
    }

    [Theory(DisplayName = "[SEC][APIL-199] F2 a record route says records are not mapped, and the class it names "
        + "asks what was written")]
    [InlineData("[Authorize] [K.Keep] ", "Keep,Authorize", "keep")]
    [InlineData("[RequirePermission(\"p\")] ", "RequirePermission", "reach,permission:p")]
    public async Task A_record_route_is_declared_as_a_class(string checks, string reported, string asked)
    {
        var refused = PlacementRun.Build("Host", Mapped("record", Head, checks));

        Refused(refused, [.. reported.Split(',').Select(gate => Unserved("R.X", gate, Method))]);
        var followed = Head + "[Authorize] " + Mapped("class", "", checks);
        await Rest(PlacementRun.Build("Host", followed), Route, asked);
        Clean(PlacementRun.Build("Host", Mapped("record", Head, "")));
    }

    [Fact(DisplayName = "[SEC][APIL-199] F2 a gate on a record route parameter moves to the method of a class")]
    public async Task A_record_parameter_gate_is_moved_to_a_class_method()
    {
        var refused = PlacementRun.Build(
            "Host", Mapped("record", Head, "[Authorize] ", "[K.Keep] Guid tenantId"));

        Refused(refused,
            Unserved("R.X", "Authorize", Method),
            Unserved("R.X", "Keep", "it is on a parameter or return value in R, a record, whose routes are not "
                + "mapped; declare R as a class with [Authorize] and put it on that method, or remove this one"));
        var followed = Head + "[Authorize] " + Mapped("class", "", "[K.Keep] ");
        await Rest(PlacementRun.Build("Host", followed), Route, "keep");
    }

    [Fact(DisplayName = "[SEC][APIL-199] F2 [Authorize] on a record controller is covered by the class it names")]
    public async Task A_record_controller_attribute_names_a_class()
    {
        var refused = PlacementRun.Build("Host", "[Authorize] " + Mapped("record", "", ""));

        Refused(refused, Unserved("R", "Authorize", "it is on R, a record, whose routes are not mapped, so ApiLite "
            + "protects no call of it; declare R as a class, which maps every action it declares under this "
            + "[Authorize], or remove this one"));
        var followed = PlacementRun.Build("Host", "[Authorize] " + Mapped("class", "", ""));
        await Anonymous(followed, Route, 401);
        Clean(PlacementRun.Build("Host", Mapped("record", "", "")));
    }

    [Fact(DisplayName = "[SEC][APIL-199] F2 a gate on a record controller type moves to a class action")]
    public async Task A_record_type_gate_is_moved_to_a_class_action()
    {
        var refused = PlacementRun.Build("Host", Head + "[K.Keep] " + Mapped("record", "", "[Authorize] "));

        Refused(refused,
            Unserved("R.X", "Authorize", Method),
            Unserved("R", "Keep", "it is on a type, and a gate is read from a method only; R is a record, whose "
                + "routes are not mapped, so declare it as a class with [Authorize] and put the gate on each action "
                + "or tool, or remove it"));
        var followed = Head + "[Authorize] " + Mapped("class", "", "[K.Keep] ");
        await Rest(PlacementRun.Build("Host", followed), Route, "keep");
    }

    private static Task Rest(PlacementRun.Unit host, string route, string asked) =>
        RemedyRun.Rest(host, host, route, 403, asked);
}
