using Xunit;
using static Neemle.ApiLite.Tests.RemedyRun;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ReplacedByNewTests
{
    private const string Replace = "; or, if this method is meant to be public, declare it with 'new' instead of "
        + "'override'";

    private static string Pair(string behind, string served, string route, string modifier) =>
        $"public class B {{ {behind}public virtual Task<IResult> Run() => {Ran}; }}\n"
        + $"[ApiController(\"a\")] public class A : B {{ {served}[Get(\"{route}\")] "
        + $"public {modifier} Task<IResult> Run() => {Ran}; }}\n";

    [Theory(DisplayName = "[SEC][APIL-199] the 'new' remedy of an inherited declaration leads to a build")]
    [InlineData("[K.Keep] ", "[Authorize] ", "Keep",
        "the served method carries no gate of its own; put one on it, or remove this one")]
    [InlineData("[RequirePermission(\"p\")] ", "[Authorize] ", "RequirePermission",
        "the served method carries no permission of its own; put one on it, or remove this one")]
    [InlineData("[Authorize] ", "", "Authorize",
        "it is on an overridden, implemented or overriding declaration, and the served method does not carry it; "
        + "put it on that method")]
    public void The_new_remedy_is_followed(string behind, string served, string named, string why)
    {
        var head = PlacementRun.Model + PlacementRun.Gates;

        var refused = PlacementRun.Build("Host", head + Pair(behind, served, "x", "override"));

        Refused(refused, $"APILITE063: A.Run: the gate attribute [{named}] is never asked: {why}{Replace}");
        Clean(PlacementRun.Build("Host", head + Pair(behind, served, "x", "new")));
    }

    [Theory(DisplayName = "[SEC][APIL-199] R2 a 'new' method that hides nothing of the base leaves the base refused")]
    [InlineData("[K.Keep] ", "Keep")]
    [InlineData("[Authorize] ", "Authorize")]
    public void A_new_overload_hides_nothing(string behind, string named)
    {
        var classes = $"public class B {{ {behind}public virtual Task<IResult> Run() => {Ran}; }}\n"
            + "[ApiController(\"a\")] public class A : B { [Authorize] [Get(\"x\")] "
            + $"public new Task<IResult> Run(int other) => {Ran}; }}\n";

        var refused = PlacementRun.Build("Host", PlacementRun.Model + PlacementRun.Gates + classes);

        Assert.Contains(refused.Errors, e => e.StartsWith(
            $"APILITE063: B.Run: the gate attribute [{named}] is never asked: ", StringComparison.Ordinal));
    }

    [Theory(DisplayName = "[SEC][APIL-199] R2 a 'new' method of a class that does not derive from the base's class "
        + "hides nothing")]
    [InlineData("[K.Keep] ", "Keep")]
    [InlineData("[Authorize] ", "Authorize")]
    public void A_new_method_of_another_class_hides_nothing(string behind, string named)
    {
        var classes = $"public class B {{ {behind}public virtual Task<IResult> Run() => {Ran}; }}\n"
            + "[ApiController(\"a\")] public class Other { [Authorize] [Get(\"x\")] "
            + $"public new Task<IResult> Run() => {Ran}; }}\n";

        var refused = PlacementRun.Build("Host", PlacementRun.Model + PlacementRun.Gates + classes);

        Assert.Contains(refused.Errors, e => e.StartsWith(
            $"APILITE063: B.Run: the gate attribute [{named}] is never asked: ", StringComparison.Ordinal));
    }

    [Theory(DisplayName = "[SEC][APIL-199] a method hidden with no 'new', or one that cannot be overridden, is still "
        + "refused")]
    [InlineData("virtual", "")]
    [InlineData("", "new")]
    public void Only_an_overridable_method_replaced_by_new_is_silent(string declared, string modifier)
    {
        var classes = $"public class B {{ [K.Keep] public {declared} Task<IResult> Run() => {Ran}; }}\n"
            + $"[ApiController(\"a\")] public class A : B {{ [Authorize] [Get(\"x\")] "
            + $"public {modifier} Task<IResult> Run() => {Ran}; }}\n";

        var refused = PlacementRun.Build("Host", PlacementRun.Model + PlacementRun.Gates + classes);

        Assert.Contains(refused.Errors, e => e.StartsWith("APILITE063: B.Run: ", StringComparison.Ordinal));
    }
}
