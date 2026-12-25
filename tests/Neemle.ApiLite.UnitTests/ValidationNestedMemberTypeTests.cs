using System.Text.RegularExpressions;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationNestedMemberTypeTests
{
    private const string Phrase = "an `Optional<T>` of any other type";

    public static TheoryData<string, string> Refused => new()
    {
        { "Bad", "a class with no checked rule" },
        { "Gen<int>", "a generic class" },
        { "Pt", "a struct or its nullable" },
        { "Pt?", "a struct or its nullable" },
        { "RPt", "a struct or its nullable" },
        { "IFace", "an interface" },
        { "object", "`object`" },
        { "string", "`string`" },
        { "int", "a number or its nullable" },
        { "int?", "a number or its nullable" },
        { "Kind", "an enum" },
        { "Addr[][]", "an array or a list of arrays or lists" },
        { "System.Collections.Generic.IEnumerable<Addr>", "any other collection" },
        { "System.Uri", "a class of a referenced assembly" },
        { "Optional<Bad>", Phrase },
        { "Optional<Gen<int>>", Phrase },
        { "Optional<Pt>", Phrase },
        { "Optional<int>", Phrase },
        { "Optional<int?>", Phrase },
        { "Optional<string>", Phrase },
        { "Optional<object>", Phrase },
        { "Optional<IFace>", Phrase },
        { "Optional<Kind>", Phrase },
        { "Optional<Addr[][]>", Phrase },
        { "Optional<System.Collections.Generic.IEnumerable<Addr>>", Phrase },
        { "Optional<System.Uri>", Phrase },
        { "Optional<Optional<Addr>>", Phrase },
        { "Clearable<int>", "a `Clearable<T>`" },
        { "Clearable<Pt>", "a `Clearable<T>`" },
        { "Clearable<RPt>", "a `Clearable<T>`" },
    };

    public static TheoryData<string> Taken => new()
    {
        "Addr", "Addr?", "Rec", "Addr.Inner", "Abs", "Optional<Addr>", "Optional<Rec>", "Optional<Addr.Inner>",
        "Addr[]", "System.Collections.Generic.List<Addr>", "Optional<Addr[]>",
        "Optional<System.Collections.Generic.List<Addr>>",
    };

    private static GeneratorCompileHarness.Outcome Generate(string member) => AuthOpenApiRuntime.Generate(
        "namespace F { public class Addr { [Required] public string C { get; set; } = \"\"; "
        + "public class Inner { [Required] public string D { get; set; } = \"\"; } } "
        + "public class Bad { public string N { get; set; } = \"\"; } "
        + "public class Gen<T> { [Required] public string G { get; set; } = \"\"; } "
        + "public struct Pt { [Required] public string P { get; set; } } "
        + "public record struct RPt([property: Required] string Q); "
        + "public interface IFace { [Required] string I { get; set; } } public enum Kind { A } "
        + "public abstract class Abs { [Required] public string A { get; set; } = \"\"; } "
        + "public record Rec([property: Required] string R); "
        + $"public class Body {{ [Valid] public {member} Member {{ get; set; }} }} "
        + "[ApiController(\"\")] public class C { [Post(\"p\")] public Task<IResult> P(Body body) => "
        + "Task.FromResult(Results.Ok()); } }");

    private static string Paragraph()
    {
        var doc = File.ReadAllText(LibraryTree.Path("docs", "diagnostics.md"));
        var start = doc.IndexOf("`[Valid]` is checked this way too", Ordinal);
        var end = doc.IndexOf("whose validator is not called.", start, Ordinal);
        return Regex.Replace(doc[start..end], @"\s+", " ");
    }

    [Theory(DisplayName = "[UC-025] [APIL-109 D4] a [Valid] member of this type is one APILITE042 and no cascade, and "
                          + "the docs name its kind")]
    [MemberData(nameof(Refused))]
    public void A_member_the_cascade_does_not_take_is_refused(string member, string phrase)
    {
        var run = Generate(member);

        Assert.Single(run.Diagnostics, d => d.Id == "APILITE042");
        Assert.DoesNotContain("__valid", run.Text("ApiLite.Validators.g.cs"), Ordinal);
        Assert.Contains(phrase, Paragraph(), Ordinal);
    }

    [Theory(DisplayName = "[UC-025] [APIL-109 D4] a [Valid] member of this type cascades with no APILITE042")]
    [MemberData(nameof(Taken))]
    public void A_member_the_cascade_takes_cascades(string member)
    {
        var run = Generate(member);

        Assert.DoesNotContain(run.Diagnostics, d => d.Id == "APILITE042");
        Assert.Contains("__valid", run.Text("ApiLite.Validators.g.cs"), Ordinal);
    }

    [Fact(DisplayName = "[UC-025] [APIL-109 D4] the docs state that an Optional of an accepted class is taken")]
    public void The_docs_state_the_optional_exception()
    {
        var paragraph = Paragraph();

        Assert.Contains("that one reaches a checked rule), and an `Optional<T>` of such a class.", paragraph, Ordinal);
        Assert.Contains("A member of any other type (a number or its nullable,", paragraph, Ordinal);
        Assert.DoesNotContain("a struct, an interface", paragraph, Ordinal);
        Assert.DoesNotContain("a generic type)", paragraph, Ordinal);
    }
}
