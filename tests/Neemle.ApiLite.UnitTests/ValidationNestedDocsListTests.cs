using System.Text.RegularExpressions;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationNestedDocsListTests
{
    private static readonly string[] Words =
        ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve",
            "thirteen", "fourteen", "fifteen", "sixteen"];

    private static string Doc(string name) => File.ReadAllText(LibraryTree.Path("docs", name));

    private static string[] Runtime() => [.. typeof(Neemle.ApiLite.Validation.ValidAttribute).Assembly.GetTypes()
        .Where(type => type.Namespace == "Neemle.ApiLite.Validation" && type.IsSubclassOf(typeof(Attribute)))
        .Select(type => type.Name[..^"Attribute".Length]).Order()];

    private static string[] Names(string text, string pattern) => [.. Regex.Matches(text, pattern)
        .Select(match => match.Groups[1].Value).Where(name => !name.StartsWith("APILITE", Ordinal)).Order()];

    private static string Between(string text, string from, string to)
    {
        var start = text.IndexOf(from, Ordinal);
        Assert.True(start >= 0, from);
        var end = text.IndexOf(to, start + from.Length, Ordinal);
        Assert.True(end > start, to);
        return text[start..end];
    }

    private static string Bullet() => GeneratorCompileHarness.Flat(
        Between(Doc("diagnostics.md"), "- **APILITE030**:", "- **APILITE033**:"));

    [Fact(DisplayName = "[UC-025] [APIL-109 E1 E2] each docs list of the validation attributes is the runtime's set, "
                        + "exactly, and the count word is its size")]
    public void The_lists_are_the_runtime_set()
    {
        var runtime = Runtime();
        var migration = Doc("migration-model-declaration.md");
        var counted = Between(migration, "the " + Words[runtime.Length] + " validation attributes", "are in");
        var concepts = Between(
            Doc("concepts.md"), "validation attributes of `Neemle.ApiLite.Validation` (", "properties.");

        Assert.Equal(13, runtime.Length);
        Assert.Equal(runtime, Names(counted, "`([A-Za-z]+)`"));
        Assert.Equal(runtime, Names(concepts, "`([A-Za-z]+)`"));
        Assert.Equal(runtime, Names(Between(Bullet(), "on the body type (", ") but cannot"), @"`\[([A-Za-z]+)\]`"));
    }

    private static string Source(string attribute, string member) =>
        "namespace F { public class Addr { [Required] public string C { get; set; } = \"\"; } public enum Kind { A }\n"
        + "public static class H { public static bool Ok(object v) => true; }\n"
        + $"public class Body<T> {{ [{attribute}] public {member} Member {{ get; set; }} }}\n"
        + "[ApiController(\"\")] public class C { [Post(\"p\")] public Task<IResult> P(Body<int> body) => "
        + "Task.FromResult(Results.Ok()); } }";

    private static readonly Dictionary<string, (string Taken, string Attribute, string Untaken, string Bad)> Probes =
        new()
    {
        ["Required"] = ("string", "Required", "Kind", "Required"),
        ["Email"] = ("string", "Email", "Kind", "Email"),
        ["MinLength"] = ("string", "MinLength(1)", "Kind", "MinLength(1)"),
        ["MaxLength"] = ("string", "MaxLength(5)", "Kind", "MaxLength(5)"),
        ["Minimum"] = ("int", "Minimum(1)", "Kind", "Minimum(1)"),
        ["Maximum"] = ("int", "Maximum(5)", "Kind", "Maximum(5)"),
        ["OneOf"] = ("string", "OneOf(\"a\")", "Kind", "OneOf(\"a\")"),
        ["Pattern"] = ("string", "Pattern(\"a\")", "Kind", "Pattern(\"a\")"),
        ["MinItems"] = ("int[]", "MinItems(1)", "Kind", "MinItems(1)"),
        ["MaxItems"] = ("int[]", "MaxItems(5)", "Kind", "MaxItems(5)"),
        ["Check"] = ("int", "Check(typeof(H), \"Ok\")", "int", "Check(typeof(H), \"Nope\")"),
        ["Valid"] = ("Addr", "Valid", "Kind", "Valid"),
        ["Url"] = ("string", "Url", "Kind", "Url"),
    };

    private static bool Warns(string attribute, string member) => AuthOpenApiRuntime
        .Generate(Source(attribute, member)).Diagnostics.Any(d => d.Id == "APILITE030");

    [Fact(DisplayName = "[UC-025] [APIL-109 E2] the APILITE030 lists are what a real generic body raises, attribute "
                        + "by attribute: a rule on a taken type, and a rule on a type it does not take")]
    public void The_apilite030_lists_match_a_real_consumer()
    {
        var runtime = Runtime();
        var counts = Bullet()[Bullet().IndexOf("counts as a rule:", Ordinal)..];
        var no = Between(counts, "does not take. ", "is no rule");
        var yes = counts[..counts.IndexOf(no, Ordinal)];

        Assert.Equal(runtime, Probes.Keys.Order().ToArray());
        Assert.All(runtime, name => Assert.True(Warns(Probes[name].Attribute, Probes[name].Taken), name));
        var raises = runtime.Where(name => Warns(Probes[name].Bad, Probes[name].Untaken)).ToArray();
        Assert.Equal(raises, Names(yes, @"`\[([A-Za-z]+)\]`"));
        Assert.Equal([.. runtime.Except(raises).Order()], Names(no, @"`\[([A-Za-z]+)\]`"));
    }

    private const string Consumers = """
        namespace F
        {
            public static class H { public static bool Refuse(object v) => false; }
            public class Checked { [Check(typeof(H), "Refuse", ErrorMessage = "bad check")] public int N { get; set; } }
            public class Addr { [Required] public string? C { get; set; } }
            public class Nested { [Valid] public Addr? Home { get; set; } }
            [ApiController("")]
            public class C
            {
                [Post("c")] public Task<IResult> A(Checked body) => Task.FromResult(Results.Ok());
                [Post("v")] public Task<IResult> B(Nested body) => Task.FromResult(Results.Ok());
            }
        }
        """;

    [Theory(DisplayName = "[UC-025] [APIL-109 E1] a type whose only attribute is [Check] or [Valid] gets a validator "
                          + "and refuses a body")]
    [InlineData("c", "{\"n\":1}", "{\"error\":\"bad check\"}")]
    [InlineData("v", "{\"home\":{}}", "{\"error\":\"C is required\"}")]
    public async Task Check_and_valid_make_a_rule_of_their_own(string route, string body, string answer)
    {
        var assembly = AuthOpenApiRuntime.Build(Consumers);

        Assert.Equal((400, answer), await AuthOpenApiRuntime.Call(assembly, route, "POST", body));
    }

    [Fact(DisplayName = "[UC-025] [APIL-109 E1] the concepts page names Check and Valid as rules of their own and "
                        + "states no pair absolute")]
    public void The_concepts_paragraph_states_what_was_probed()
    {
        var doc = Doc("concepts.md");

        Assert.Contains("`[Check]` and `[Valid]` make a rule by the conditions of their own sections", doc, Ordinal);
        Assert.Contains("and not by a pair of this list.", doc, Ordinal);
        Assert.DoesNotContain("Any other pair makes no rule", doc, Ordinal);
        Assert.DoesNotContain("A rule is one of these pairs", doc, Ordinal);
        Assert.DoesNotContain("a member of any other type under", doc, Ordinal);
    }
}
