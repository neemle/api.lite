using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationNestedRestNameTests
{
    private const string Source = """
        namespace F
        {
            public class Inner
            {
                [Required(ErrorMessage = "{Field} is needed"), JsonPropertyName("zip_code")]
                public string PostalCode { get; set; } = "";
            }
            public class Outer { [Valid, JsonPropertyName("home_address")] public Inner? HomeAddress { get; set; } }
            public class Mid { [Valid] public Inner? Deep { get; set; } }
            public class Top { [Valid] public Mid? Mid { get; set; } }
            public class Plain
            {
                [Required(ErrorMessage = "{Field} is needed")] public string Title { get; set; } = "";
            }
            public class Cover { [Valid, JsonPropertyName("the_plain")] public Plain? ThePlain { get; set; } }
            public class Level { [Valid] public Plain? Plain { get; set; } }
            public class Loop
            {
                [Valid, JsonPropertyName("other_one")] public Back? OtherOne { get; set; }
                [Required] public string Code { get; set; } = "";
            }
            public class Back { [Valid] public Loop? Again { get; set; } }
            public class Named { [Required(ErrorMessage = "{Name} is needed")] public string Label { get; set; } = ""; }
            public class Bare { [Required] public string Code { get; set; } = ""; }
            public class Holds
            {
                [Valid] public Named? Named { get; set; }
                [Valid] public Bare? Bare { get; set; }
            }
            [ApiController("")]
            public class C
            {
                [Post("o")] public Task<IResult> O(Outer body) => Task.FromResult(Results.Ok());
                [Post("t")] public Task<IResult> T(Top body) => Task.FromResult(Results.Ok());
                [Post("c")] public Task<IResult> K(Cover body) => Task.FromResult(Results.Ok());
                [Post("l")] public Task<IResult> L(Level body) => Task.FromResult(Results.Ok());
                [Post("y")] public Task<IResult> Y(Loop body) => Task.FromResult(Results.Ok());
                [Post("h")] public Task<IResult> H(Holds body) => Task.FromResult(Results.Ok());
            }
        }
        """;

    private static string Text() => AuthOpenApiRuntime.Generate(Source).Text("ApiLite.Validators.g.cs");

    private static string[] Methods(string text) =>
        [.. Regex.Matches(text, @"static string\? (?<m>Validate\w*)\(global::F\.(?<t>\w+) d(?<p>, string path)?\)")
            .Select(m => m.Groups["t"].Value + "." + m.Groups["m"].Value + (m.Groups["p"].Success ? "+path" : ""))
            .Order()];

    [Fact(DisplayName = "[UC-025] [APIL-109 AC 11] ValidateRest is written for a type that needs it through its own "
                        + "rule, its cascade member's REST name, or a target that needs it, and for no other")]
    public void Needing_a_rest_name_is_transitive()
    {
        Assert.Equal(
            [.. new[]
            {
                "Back.Validate", "Bare.Validate", "Bare.Validate+path", "Cover.Validate", "Cover.ValidateRest",
                "Holds.Validate", "Inner.Validate", "Inner.Validate+path", "Inner.ValidateRest",
                "Inner.ValidateRest+path", "Level.Validate", "Loop.Validate", "Mid.Validate",
                "Mid.Validate+path", "Mid.ValidateRest", "Mid.ValidateRest+path", "Named.Validate",
                "Named.Validate+path", "Outer.Validate", "Outer.ValidateRest", "Plain.Validate",
                "Plain.Validate+path", "Top.Validate", "Top.ValidateRest",
            }.Order()],
            Methods(Text()));
    }

    private static object Make(Assembly assembly, string type, params (string Member, object? Value)[] values)
    {
        var clr = assembly.GetType("F." + type)!;
        var made = Activator.CreateInstance(clr)!;
        foreach (var (member, value) in values) clr.GetProperty(member)!.SetValue(made, value);
        return made;
    }

    private static string? Validate(Assembly assembly, string name, object instance, params string[] path)
    {
        var types = new[] { instance.GetType() }.Concat(path.Select(_ => typeof(string))).ToArray();
        return (string?)assembly.GetType("Neemle.ApiLite.Validation.GeneratedValidation")!
            .GetMethod(name, types)!.Invoke(null, [instance, .. path]);
    }

    [Fact(DisplayName = "[UC-025] [APIL-109 AC 11] the MCP validator names each path segment with the MCP name and "
                        + "the REST validator with the REST name, at both levels, and the one-argument form is the "
                        + "path form with an empty path")]
    public void Each_validator_names_the_path_with_its_own_scheme()
    {
        var assembly = AuthOpenApiRuntime.Build(Source);
        var outer = Make(assembly, "Outer", ("HomeAddress", Make(assembly, "Inner")));
        var top = Make(assembly, "Top", ("Mid", Make(assembly, "Mid", ("Deep", Make(assembly, "Inner")))));
        var inner = Make(assembly, "Inner");

        Assert.Equal("homeAddress.postalCode is needed", Validate(assembly, "Validate", outer));
        Assert.Equal("home_address.zip_code is needed", Validate(assembly, "ValidateRest", outer));
        Assert.Equal("mid.deep.postalCode is needed", Validate(assembly, "Validate", top));
        Assert.Equal("mid.deep.zip_code is needed", Validate(assembly, "ValidateRest", top));
        var named = Make(assembly, "Holds", ("Named", Make(assembly, "Named")));
        var bare = Make(assembly, "Holds", ("Bare", Make(assembly, "Bare")));
        Assert.Equal("Label is needed", Validate(assembly, "Validate", named));
        Assert.Equal("Code is required", Validate(assembly, "Validate", bare));
        Assert.Equal("x.postalCode is needed", Validate(assembly, "Validate", inner, "x."));
        Assert.Equal("x.zip_code is needed", Validate(assembly, "ValidateRest", inner, "x."));
        Assert.Equal(Validate(assembly, "Validate", inner), Validate(assembly, "Validate", inner, ""));
        Assert.Equal(Validate(assembly, "ValidateRest", inner), Validate(assembly, "ValidateRest", inner, ""));
    }

    [Theory(DisplayName = "[UC-025] [APIL-109 AC 11] a REST body is refused with the REST path of the member")]
    [InlineData("o", "{\"home_address\":{}}", "{\"error\":\"home_address.zip_code is needed\"}")]
    [InlineData("t", "{\"mid\":{\"deep\":{}}}", "{\"error\":\"mid.deep.zip_code is needed\"}")]
    [InlineData("c", "{\"the_plain\":{}}", "{\"error\":\"the_plain.title is needed\"}")]
    [InlineData("l", "{\"plain\":{}}", "{\"error\":\"plain.title is needed\"}")]
    [InlineData("y", "{}", "{\"error\":\"Code is required\"}")]
    [InlineData("h", "{\"named\":{}}", "{\"error\":\"Label is needed\"}")]
    [InlineData("h", "{\"bare\":{}}", "{\"error\":\"Code is required\"}")]
    public async Task A_rest_body_is_refused_with_the_rest_path(string route, string body, string answer)
    {
        var assembly = AuthOpenApiRuntime.Build(Source);

        Assert.Equal((400, answer), await AuthOpenApiRuntime.Call(assembly, route, "POST", body));
    }

    [Fact(DisplayName = "[UC-025] [APIL-109 AC 11] a member whose nested object is absent is skipped on the REST "
                        + "route too")]
    public async Task An_absent_nested_object_is_skipped_on_rest()
    {
        var assembly = AuthOpenApiRuntime.Build(Source);

        Assert.Equal(200, (await AuthOpenApiRuntime.Call(assembly, "o", "POST", "{}")).Status);
    }

    [Fact(DisplayName = "[UC-025] [APIL-109 AC 11] a cycle's cascade members are left out of the REST validator too, "
                        + "so the endpoint of a type on a cycle still builds and checks its own rules")]
    public void A_cycle_adds_no_rest_validator()
    {
        var text = Text();

        Assert.DoesNotContain("ValidateRest(global::F.Loop", text, StringComparison.Ordinal);
        Assert.DoesNotContain("ValidateRest(global::F.Back", text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[UC-025] [APIL-109 AC 11] the docs state the path of a nested refusal and which types get "
                        + "ValidateRest")]
    public void The_docs_state_the_rest_path()
    {
        var doc = File.ReadAllText(LibraryTree.Path("docs", "diagnostics.md"));

        Assert.Contains("So does a type with a `[Valid]` member whose two names differ", doc, StringComparison.Ordinal);
        Assert.Contains("A `{Field}` in the text of a rule of a nested object names the member by", doc,
            StringComparison.Ordinal);
        Assert.Contains("`home_address.zip_code is needed` on a REST body", doc, StringComparison.Ordinal);
        Assert.Contains("`{Name}` and the default texts carry no path: `Code is required` is the refusal of a", doc,
            StringComparison.Ordinal);
    }

    private static string Doc(string path) => File.ReadAllText(LibraryTree.Path(path.Split('/')));

    private static readonly string[] AttributeDocs = ["docs/migration-model-declaration.md", "docs/concepts.md"];

    [Fact(DisplayName = "[UC-025] [APIL-109 D2] the docs list every validation attribute of the runtime and count "
                        + "them")]
    public void The_docs_list_every_validation_attribute()
    {
        var names = typeof(Neemle.ApiLite.Validation.ValidAttribute).Assembly.GetTypes()
            .Where(type => type.Namespace == "Neemle.ApiLite.Validation" && type.IsSubclassOf(typeof(Attribute)))
            .Select(type => type.Name[..^"Attribute".Length]).ToArray();

        Assert.Equal(12, names.Length);
        Assert.Contains("the twelve validation attributes", Doc(AttributeDocs[0]), StringComparison.Ordinal);
        Assert.All(AttributeDocs, path => Assert.All(
            names, name => Assert.Contains("`" + name + "`", Doc(path), StringComparison.Ordinal)));
    }
}
