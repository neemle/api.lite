using System.Text;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthOpenApiBodyWidthTests
{
    private static string Wide(string prefix, int types)
    {
        var text = new StringBuilder("public class " + prefix + "Root { ");
        for (var i = 1; i < types; i++) text.Append("public " + prefix + "W" + i + " P" + i + " { get; set; } ");
        text.Append("} ");
        for (var i = 1; i < types; i++)
            text.Append("public class " + prefix + "W" + i + " { public int V { get; set; } } ");
        return text.ToString();
    }

    private static string Controller(string name, string body) =>
        "[ApiController(\"" + name + "\")] public class " + name + "C { [Post(\"x\")] public Task<IResult> A(" + body
        + " body) => Task.FromResult(Results.Ok()); } ";

    private static GeneratorCompileHarness.Outcome Run(string source)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "Width_" + Guid.NewGuid().ToString("N"),
            [GeneratorCompileHarness.Parse(AuthOpenApiRuntime.Usings + source)],
            GeneratorCompileHarness.PlatformReferences(), nullable: false);
        return GeneratorCompileHarness.Run(compilation, new Generator.OpenApiGenerator());
    }

    private static string[] NoEnd(GeneratorCompileHarness.Outcome run) =>
        [.. run.Diagnostics.Where(d => d.Id == "APILITE066").Select(d => d.GetMessage())];

    [Fact(DisplayName = "[UC-030] [APIL-131 F15] a body that reaches 2000 distinct types is described in full and "
                        + "reports nothing")]
    public void Two_thousand_types_are_described()
    {
        var run = Run("namespace B { " + Wide("", 2000) + Controller("a", "Root") + " }");

        Assert.Empty(NoEnd(run));
        var text = run.Text("ApiLite.OpenApi.g.cs");
        Assert.Contains("W1999", text);
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 F15] the 2001st type is refused with a text that says the body is wide and "
                        + "names remedies the owner can apply, not only the nesting one")]
    public void The_two_thousand_and_first_type_is_refused()
    {
        var run = Run("namespace B { " + Wide("", 2001) + Controller("a", "Root") + " }");

        var message = Assert.Single(NoEnd(run));
        Assert.Contains("'B.aC.A(body)'", message);
        Assert.Contains("more than 2000 distinct types", message);
        Assert.Contains("'B.W2000', reached through 'Root.p2000', is the first one over", message);
        Assert.Contains("split the action into actions that take a part of the body each", message);
        Assert.Contains("leave out the members the request does not carry", message);
        Assert.DoesNotContain("more than 64 levels deep", message);
        Assert.DoesNotContain("declared in assembly", message);
        Assert.DoesNotContain("W2000", run.Text("ApiLite.OpenApi.g.cs"));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 F15] the 2000 types are counted for one controller: two controllers that "
                        + "reach 1500 each build, and a controller whose bodies together reach 2001 is refused once")]
    public void The_cap_is_for_one_controller()
    {
        var two = Run("namespace B { " + Wide("A", 1500) + Wide("D", 1500) + Controller("a", "ARoot")
            + Controller("d", "DRoot") + " }");
        var together = Run("namespace B { " + Wide("A", 1001) + Wide("D", 1001) + "[ApiController(\"t\")] "
            + "public class TC { [Post(\"x\")] public Task<IResult> A(ARoot body) => Task.FromResult(Results.Ok()); "
            + "[Post(\"y\")] public Task<IResult> D(DRoot body) => Task.FromResult(Results.Ok()); } }");

        Assert.Empty(NoEnd(two));
        var message = Assert.Single(NoEnd(together));
        Assert.Contains("'B.TC.D(body)'", message);
        Assert.Contains("more than 2000 distinct types", message);
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 F15] the cap holds for bodies as well as for members: the 2001st body of a "
                        + "controller is reported naming itself")]
    public void The_two_thousand_and_first_body_is_refused()
    {
        var numbers = Enumerable.Range(1, 2001).ToArray();
        var types = string.Concat(numbers.Select(i => "public class B" + i + " { public int V { get; set; } } "));
        var actions = string.Concat(numbers.Select(i => "[Post(\"p" + i + "\")] public Task<IResult> A" + i + "(B" + i
            + " body) => Task.FromResult(Results.Ok()); "));

        var run = Run("namespace B { " + types + "[ApiController(\"\")] public class C { " + actions + " } }");

        var message = Assert.Single(NoEnd(run));
        Assert.Contains("'B.C.A2001(body)'", message);
        Assert.Contains("'B.B2001', reached through 'body', is the first one over", message);
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 F15] a wide body of a referenced assembly names the assembly and what the "
                        + "host can do")]
    public void A_wide_body_of_a_referenced_assembly_names_the_assembly()
    {
        var library = AuthOpenApiRuntime.Library("namespace Shop { " + Wide("", 2001) + " }");
        var compilation = GeneratorCompileHarness.Compile(
            "WidthHost", AuthOpenApiRuntime.Usings + "namespace B { " + Controller("a", "Shop.Root") + " }",
            [.. GeneratorCompileHarness.PlatformReferences(), library], nullable: false);

        var run = GeneratorCompileHarness.Run(compilation, new Generator.OpenApiGenerator());

        var message = Assert.Single(NoEnd(run));
        Assert.Contains("'W2000' is declared in assembly ShopLib", message);
        Assert.Contains("ask the owner of that assembly to narrow that type", message);
    }
}
