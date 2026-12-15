using Xunit;
using static Neemle.ApiLite.Tests.RemedyRun;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class UnservedAuthorizeTests
{
    private const string Mapping = "using Microsoft.AspNetCore.Builder;\nusing Microsoft.AspNetCore.Routing;\n";

    private const string Served = "[ApiController(\"admin\")] public class Admin { [Authorize] [Get(\"secrets\")] "
        + "public Task<IResult> Secrets() => " + Ran + "; }\n";

    private static string Unserved(string carrier, string gate = "Authorize") =>
        $"APILITE063: {carrier}: the gate attribute [{gate}] is never asked: it is not on an action or tool the "
        + "generator serves, so ApiLite protects no call of this method; protect the mapping yourself, serve it as "
        + "an [ApiController] action with [Authorize], or put [Authorize] on the action or tool that calls it, and "
        + "then remove this one";

    private static string Record(string carrier, string gate) =>
        $"APILITE063: {carrier}: the gate attribute [{gate}] is never asked: it is not on an action or tool the "
        + "generator serves, because R is a record and the routes of a record are not mapped; declare R as a class "
        + "with [Authorize], which maps every action it declares, or remove this one";

    [Theory(DisplayName = "[SEC][APIL-199] L2 [Authorize] on a mapped lambda, a mapped method or a local function "
        + "is refused and removed")]
    [InlineData("public static class Extra { public static void Map(IEndpointRouteBuilder app) => "
        + "app.MapGet(\"/x\", {0}() => \"s\"); }", "Extra.Map (lambda)")]
    [InlineData("public static class Extra { {0}public static string Secrets() => \"s\"; "
        + "public static void Map(IEndpointRouteBuilder app) => app.MapGet(\"/x\", Secrets); }", "Extra.Secrets")]
    [InlineData("public static class Extra { public static string Run() { {0}static string Secret() => \"s\"; "
        + "return Secret(); } }", "Extra.Run.Secret")]
    public void An_unserved_method_is_refused(string types, string carrier)
    {
        var refused = PlacementRun.Build(
            "Host", Mapping + types.Replace("{0}", "[Authorize] ", StringComparison.Ordinal));

        Refused(refused, Unserved(carrier));
        Clean(PlacementRun.Build("Host", Mapping + types.Replace("{0}", "", StringComparison.Ordinal)));
    }

    [Theory(DisplayName = "[SEC][APIL-199] N2 a local function in a lambda and a lambda in a local function are "
        + "named in order")]
    [InlineData("public static class Extra { public static void Map(IEndpointRouteBuilder app) => "
        + "app.MapGet(\"/x\", () => { {0}static string Secret() => \"s\"; return Secret(); }); }",
        "Extra.Map (lambda).Secret")]
    [InlineData("public static class Extra { public static string Run() { string Local() { var f = {0}() => \"s\"; "
        + "return f(); } return Local(); } }", "Extra.Run.Local (lambda)")]
    public void A_nested_carrier_is_named_in_order(string types, string carrier)
    {
        var refused = PlacementRun.Build(
            "Host", Mapping + types.Replace("{0}", "[Authorize] ", StringComparison.Ordinal));

        Refused(refused, Unserved(carrier));
        Clean(PlacementRun.Build("Host", Mapping + types.Replace("{0}", "", StringComparison.Ordinal)));
    }

    [Fact(DisplayName = "[SEC][APIL-199] L2 the method is served as an action, or its caller is, and the other "
        + "attribute removed")]
    public async Task The_method_or_its_caller_is_served_with_authorize()
    {
        var helper = "public static class Helper { [Authorize] public static string Secret() => \"s\"; }\n";
        Refused(PlacementRun.Build("Host", helper), Unserved("Helper.Secret"));

        await Anonymous(PlacementRun.Build("Host", Served), "/admin/secrets", 401);
        var caller = helper.Replace("[Authorize] ", "") + Served.Replace(Ran, "Task.FromResult(Results.Text("
            + "Helper.Secret()))");
        await Anonymous(PlacementRun.Build("Host", caller), "/admin/secrets", 401);
    }

    [Theory(DisplayName = "[SEC][APIL-199] L3 an access attribute on a record controller says it is not served, and "
        + "a class is")]
    [InlineData("[Authorize] ", "Authorize", "reach")]
    [InlineData("[Authorize] [K.Keep] ", "Keep,Authorize", "keep")]
    public async Task A_record_controller_is_not_served(string attributes, string reported, string asked)
    {
        var record = "[ApiController(\"t/{tenantId}\")] public record R { " + attributes
            + "[Get(\"x\")] public Task<IResult> X(Guid tenantId) => " + Ran + "; }\n";
        var head = PlacementRun.Model + PlacementRun.Gates;

        var refused = PlacementRun.Build("Host", head + record);

        Refused(refused, [.. reported.Split(',').Select(gate => Record("R.X", gate))]);
        var followed = PlacementRun.Build("Host", head + record.Replace("public record R", "public class R"));
        await Rest(followed, followed, "/t/{tenantId}/x", asked == "keep" ? 403 : 200, asked);
    }

    [Theory(DisplayName = "[APIL-199] [Authorize] on or behind a served method is silent")]
    [InlineData(Served)]
    [InlineData("public class B { [Authorize] public virtual Task<IResult> X() => " + Ran + "; } "
        + "[ApiController(\"b\")] public class A : B { [Authorize] [Get(\"x\")] public override Task<IResult> X() => "
        + Ran + "; }")]
    [InlineData("public class Tools { [McpTool(\"a.x\")] [Authorize] public Task Run() => Task.CompletedTask; }")]
    public void An_attribute_on_a_served_call_is_silent(string types) => Clean(PlacementRun.Build("Host", types));
}
