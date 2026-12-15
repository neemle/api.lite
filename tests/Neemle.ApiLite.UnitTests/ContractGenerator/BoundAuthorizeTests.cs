using Xunit;
using static Neemle.ApiLite.Tests.RemedyRun;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class BoundAuthorizeTests
{
    private const string Body = "[Authorize] public sealed record Wipe(string Name);\n";

    private const string Read = "a type this call binds from the request, and [Authorize] is read from the action or "
        + "tool method and its class only; ";

    private static string Never(string call, string type, string remedy) =>
        $"APILITE063: {call}: the gate attribute [Authorize] is never asked: it is on {type}, " + Read + remedy;

    private static string Put(string type) =>
        $"put [Authorize] on the action or its controller, or remove it from {type}";

    private static string Fix(string assembly) =>
        $"put [Authorize] on the method or its class in {assembly}, or remove the reference to {assembly}";

    private static string Things(string method = "", string type = "") =>
        $"{type}[ApiController(\"things\")] public class Things {{ {method}[Post(\"wipe\")] "
        + $"public Task<IResult> Run(Wipe body) => {Ran}; }}\n";

    private static string Tools(string method = "") =>
        $"public class Tools {{ {Tool}{method}public Task<Outcome<Thing>> Run(Wipe body) => {Done}; }}\n";

    [Fact(DisplayName = "[SEC][APIL-199] M2 [Authorize] on a body record of an anonymous action is refused, and "
        + "moved to the action or the controller, or removed")]
    public async Task A_marked_body_of_an_anonymous_action_is_refused()
    {
        var refused = PlacementRun.Build("Host", Body + Things());

        Refused(refused, Never("Things.Run", "Wipe", Put("Wipe")));
        await Anonymous(PlacementRun.Build("Host", Body + Things(method: "[Authorize] ")), "/things/wipe", 401);
        await Anonymous(PlacementRun.Build("Host", Body + Things(type: "[Authorize] ")), "/things/wipe", 401);
        await Anonymous(
            PlacementRun.Build("Host", Body.Replace("[Authorize] ", "") + Things()), "/things/wipe", 200);
    }

    [Fact(DisplayName = "[SEC][APIL-199] M2 a body shared by an authenticated and an anonymous action reports the "
        + "anonymous one")]
    public void A_shared_body_reports_the_anonymous_call()
    {
        var both = "[ApiController(\"other\")] public class Other { [Authorize] [Post(\"keep\")] public "
            + "Task<IResult> Run(Wipe body) => " + Ran + "; }\n";

        var refused = PlacementRun.Build("Host", Body + Things() + both);

        Refused(refused, Never("Things.Run", "Wipe", Put("Wipe")));
        Clean(PlacementRun.Build("Host", Body + both));
    }

    [Fact(DisplayName = "[SEC][APIL-199] M2 [Authorize] on a tool argument type is refused unless the tool "
        + "authenticates")]
    public void A_marked_tool_argument_is_refused()
    {
        var refused = PlacementRun.Build("Host", Hosting + Body + Tools());

        Refused(refused, Never("Tools.Run", "Wipe", Put("Wipe")));
        Clean(PlacementRun.Build("Host", Hosting + Body + Tools("[Authorize] ")));
    }

    [Theory(DisplayName = "[SEC][APIL-199] M2 reads the base types and the member types of a bound body")]
    [InlineData("[Authorize] public abstract record Owned; public sealed record Wipe(string Name) : Owned;\n",
        "Owned")]
    [InlineData("[Authorize] public record Owned; public sealed record Wipe(string Name) : Owned;\n", "Owned")]
    [InlineData("[Authorize] public sealed class Inner { } public sealed record Wipe(List<Inner> Items);\n", "Inner")]
    public void A_base_or_member_type_of_a_body_is_read(string types, string carrier)
    {
        var refused = PlacementRun.Build("Host", types + Things());

        Refused(refused, Never("Things.Run", carrier, Put(carrier)));
        Clean(PlacementRun.Build("Host", types + Things(method: "[Authorize] ")));
    }

    [Fact(DisplayName = "[SEC][APIL-199] M2 reads a referenced body type of an own action")]
    public void A_referenced_body_type_is_read()
    {
        var dto = Clean(PlacementRun.Library("Dto", Body));

        var refused = PlacementRun.Build("Host", Things(), dto);

        Refused(refused, Never("Things.Run", "Wipe", Put("Wipe")));
        Clean(PlacementRun.Build("Host", Things(method: "[Authorize] "), dto));
    }

    [Fact(DisplayName = "[SEC][APIL-199] M2 a referenced tool that binds a marked type names its assembly")]
    public void A_referenced_tool_binding_a_marked_type_is_refused()
    {
        var shop = Clean(PlacementRun.Library("Shop", Body + Tools()));

        var refused = PlacementRun.Build("Host", Hosting, shop);

        Refused(refused, Never($"Tools.Run (assembly {shop.Name})", "Wipe", Fix(shop.Name)));
        Clean(PlacementRun.Build("Host", Hosting));
    }
}
