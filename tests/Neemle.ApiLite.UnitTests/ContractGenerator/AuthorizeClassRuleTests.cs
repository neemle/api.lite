using Xunit;
using static Neemle.ApiLite.Tests.RemedyRun;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthorizeClassRuleTests
{
    private const string Catalog = "[ApiController(\"catalog\")] public class Catalog { [Get(\"list\")] public "
        + "Task<IResult> List() => " + Ran + "; }\n";

    private const string PublicTools = "public class Shared { " + Tool + "public Task<Outcome<Thing>> List() => "
        + Done + "; }\n";

    private const string Own = "[Post(\"add\")] public Task<IResult> Add() => " + Ran + ";";

    private const string Inherited = "a verb or [McpTool] is not inherited";

    private static string Never(string carrier, string why) =>
        $"APILITE063: {carrier}: the gate attribute [Authorize] is never asked: {why}";

    private static string Inert(string derived, string carrier, string action) => Never(carrier,
        $"{derived} declares no action or tool of its own, and {Inherited}, so it protects nothing and {action} "
        + $"stays public; remove it from {derived}, or declare on {derived} the action or tool it is to protect");

    private static string Unserved(string carrier, string what) => Never(carrier,
        $"it is not on an action or tool the generator serves, so ApiLite protects no call of this {what}; protect "
        + "the mapping yourself, serve it as an [ApiController] action with [Authorize], or put [Authorize] on the "
        + "action or tool that calls it, and then remove this one");

    [Fact(DisplayName = "[SEC][APIL-199] M1 [Authorize] on a deriving controller with its own action is silent")]
    public async Task A_deriving_class_with_its_own_action_is_read_by_it()
    {
        var host = PlacementRun.Build(
            "Host", Catalog + "[Authorize] [ApiController(\"admin\")] public class Admin : Catalog { " + Own + " }");

        await Anonymous(host, "/admin/add", 401);
        await Anonymous(host, "/catalog/list", 200);
    }

    [Theory(DisplayName = "[SEC][APIL-199] M1 [Authorize] on a deriving class that declares nothing is refused on "
        + "that class, and removed or given an action")]
    [InlineData(Catalog, "public class Sub : Catalog { }", "Catalog.List",
        "[ApiController(\"admin\")] public class Sub : Catalog { " + Own + " }")]
    [InlineData(PublicTools + Hosting, "public class Sub : Shared { }", "Shared.List",
        "public class Sub : Shared { [McpTool(\"a.sub\", Description = \"d\", Mask = \"m\", View = typeof(View), "
        + "Serialized = typeof(Json))] public Task<Outcome<Thing>> Add() => " + Done + "; }")]
    public void An_inert_deriving_class_is_refused(string types, string derived, string action, string given)
    {
        var refused = PlacementRun.Build("Host", types + "[Authorize] " + derived);

        Refused(refused, Inert("Sub", "Sub", action));
        Clean(PlacementRun.Build("Host", types + derived));
        Clean(PlacementRun.Build("Host", types + "[Authorize] " + given));
    }

    [Fact(DisplayName = "[SEC][APIL-199] M1 an inert deriving class of a reference names its assembly and the way "
        + "out")]
    public void An_inert_deriving_class_of_a_reference_is_refused()
    {
        var shop = Declaring("Shop", PublicTools);
        var extra = Clean(PlacementRun.Library("Extra", "[Authorize] public class Sub : Shared { }", shop));

        var refused = PlacementRun.Build("Host", Hosting, extra, shop);

        Refused(refused, Inert("Sub", $"Sub (assembly {extra.Name})", $"Shared.List (assembly {shop.Name})")
            + "; fix that assembly or remove the reference");
        Clean(PlacementRun.Build("Host", Hosting, shop));
    }

    [Theory(DisplayName = "[APIL-199] a class with [Authorize] that a deriving class reads, or that is abstract, is "
        + "silent")]
    [InlineData("[Authorize] public class Middle : Catalog { } [ApiController(\"leaf\")] public class Leaf : Middle "
        + "{ " + Own + " }")]
    [InlineData("[Authorize] public abstract class Middle : Catalog { }")]
    [InlineData("[Authorize] public abstract class Marked { }")]
    public void A_class_that_is_read_or_abstract_is_silent(string types) =>
        Clean(PlacementRun.Build("Host", Catalog + types));

    [Theory(DisplayName = "[SEC][APIL-199] L2 [Authorize] on a class nothing serves is refused and removed")]
    [InlineData("public static class Handlers { public static string S() => \"s\"; }", "Handlers")]
    [InlineData("public class Marker { }", "Marker")]
    [InlineData("[ApiController(\"b\")] public class Held { [Authorize] [Get(\"x\")] public Task<IResult> X() => "
        + Ran + "; } public class Sub : Held { }", "Sub")]
    public void A_class_nothing_serves_is_refused(string types, string carrier)
    {
        var declared = types.IndexOf($"class {carrier}", StringComparison.Ordinal);
        var at = types.LastIndexOf("public ", declared, StringComparison.Ordinal);

        var refused = PlacementRun.Build("Host", types.Insert(at, "[Authorize] "));

        Refused(refused, Unserved(carrier, "class"));
        Clean(PlacementRun.Build("Host", types));
    }
}
