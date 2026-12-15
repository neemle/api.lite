using Xunit;
using static Neemle.ApiLite.Tests.RemedyRun;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class UnservedPlaceTests
{
    private const string Api = "[ApiController(\"a\")] ";

    private const string Served = "[Authorize] [Get(\"x\")] ";

    private static readonly string Head = PlacementRun.Model + PlacementRun.Gates;

    private static string Reported(PlacementRun.Unit unit) => Assert.Single(unit.Errors);

    [Theory(DisplayName = "[SEC][APIL-199] an access attribute on a record that serves nothing by it says what it "
        + "did before")]
    [InlineData("public record R { [K.Keep] public void X() { } }")]
    [InlineData(Api + "public record R { [K.Keep] public void X() { } }")]
    public void A_record_method_that_is_no_action_is_refused_as_unserved(string types) =>
        Assert.StartsWith(
            "APILITE063: R.X: the gate attribute [Keep] is never asked: it is not on an action or tool the generator "
            + "serves (a verb", Reported(PlacementRun.Build("Host", Head + types)), StringComparison.Ordinal);

    [Fact(DisplayName = "[SEC][APIL-199] L3 a gate on a parameter of a record controller's action says it is not "
        + "served")]
    public void A_parameter_of_a_record_action_is_refused()
    {
        var record = Api + "public record R { " + Served + "public Task<IResult> X([K.Keep] Guid tenantId) => " + Ran
            + "; }";

        var refused = PlacementRun.Build("Host", Head + record);

        Assert.Contains(refused.Errors, e => e.StartsWith(
            "APILITE063: R.X: the gate attribute [Keep] is never asked: it is not on an action or tool the generator "
            + "serves, so ApiLite protects no call of this method", StringComparison.Ordinal));
    }

    [Theory(DisplayName = "[SEC][APIL-199] only the method a 'new' one hides is silent")]
    [InlineData("public class B { public virtual void X() { } } public class C : B { [K.Keep] public override void "
        + "X() { } } " + Api + "public class A : C { " + Served + "public new Task<IResult> X() => " + Ran + "; }", "")]
    [InlineData("public class B { public virtual void X([K.Keep] int id = 0) { } } " + Api + "public class A : B { "
        + Served + "public new Task<IResult> X(int id = 0) => " + Ran + "; }", "")]
    [InlineData("public class B { [K.Keep] public virtual void X(int id) { } } " + Api + "public class A : B { "
        + Served + "public new Task<IResult> X(Guid tenantId) => " + Ran + "; }", "B.X")]
    [InlineData("public class B { [K.Keep] public virtual void X() { } } " + Api + "public class A { " + Served
        + "public new Task<IResult> X() => " + Ran + "; }", "B.X")]
    public void Only_the_hidden_method_is_silent(string types, string carrier)
    {
        var errors = PlacementRun.Build("Host", Head + types).Errors;

        Assert.Equal(carrier.Length == 0 ? [] : [carrier], errors.Select(e => e.Split(' ', ':')[2]));
    }

    [Fact(DisplayName = "[APIL-199] the [McpAccess] of a referenced action that is also a tool is left to the "
        + "project that serves the tool")]
    public void A_referenced_action_that_is_also_a_tool_is_not_reported_without_a_host()
    {
        var shop = Declaring("Shop", PlacementRun.Model + "public class C { } " + Api + "public class T { "
            + Tool + "[McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = \"tenantId\")] " + Served
            + "public Task<Outcome<Thing>> Run(Guid tenantId) => " + Done + "; }");

        Clean(PlacementRun.Build("Host", "", shop));
    }

    [Fact(DisplayName = "[APIL-199] a referenced inert deriving class of an authorized action is not reported")]
    public void A_referenced_inert_class_of_an_authorized_base_is_silent()
    {
        var shop = Declaring("Shop", Api + "public class C { " + Served + "public Task<IResult> X() => " + Ran + "; }");
        var extra = Clean(PlacementRun.Library("Extra", "[Authorize] public class Sub : C { }", shop));

        Clean(PlacementRun.Build("Host", "", extra, shop));
    }
}
