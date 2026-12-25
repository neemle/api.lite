using System.Text.RegularExpressions;
using Xunit;
using static System.StringComparison;
using static Neemle.ApiLite.Tests.ValidationNestedFixture;
using static Neemle.ApiLite.Tests.ValidationWatchdog;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationNestedCollectionDocsTests
{
    private const string Shared = """
        public sealed class Line { [Required] public string? Name { get; set; } }
        public sealed class Bad { public string? N { get; set; } }
        public struct Pt { [Required] public string? P { get; set; } }
        public sealed class Box<T> { [Required] public string? B { get; set; } }
        """;

    private const string Takes =
        "It also takes a `T[]`, a `List<T>`, an `IReadOnlyList<T>` or an `IReadOnlyCollection<T>` of such a class";

    private const string Others = "any other collection such as an `IEnumerable<T>`, a `HashSet<T>` or a dictionary";

    private const string Annotated = "(an element annotated as nullable is the same class)";

    private const string Sequence =
        "each element is checked in index order and the refusal is the first message of the first element that has one";

    private const string Bounds =
        "`[MinItems]` or `[MaxItems]` on the same member is checked before its elements, "
        + "whatever the order of the attributes";

    private const string NullElement =
        "A null element is skipped when the element is annotated as nullable (`List<Line?>`) and is refused when it is "
        + "not (`List<Line>`, also where nullable reference types are disabled), with `lines[1] must not be null`, and "
        + "it is refused as well where the rules of the element are left out for a cycle.";

    private const string Ordered =
        "the other rules of the member run in the order of their attributes, so `[Valid, Check(...)]` checks the "
        + "elements first and `[Check(...), Valid]` calls the method first.";

    private const string Once =
        "An element is evaluated once, in the order of its rules, up to the first refusal: a `[Check]` method is "
        + "called once for it and the refusal keeps the path of the element.";

    private static string Paragraph()
    {
        var doc = File.ReadAllText(LibraryTree.Path("docs", "diagnostics.md"));
        var start = doc.IndexOf("`[Valid]` is checked this way too", Ordinal);
        var end = doc.IndexOf("whose validator is not called.", start, Ordinal);
        return Regex.Replace(doc[start..end], @"\s+", " ");
    }

    private static bool Refuses(string member) => RunWithWatchdog(() => Build(
        Shared + "public sealed class Host { [Valid] public " + member + " Member { get; set; } }"))
        .Findings("APILITE042").Length == 1;

    public static TheoryData<string, string, bool> Claims => new()
    {
        { Takes, "List<Line>", false },
        { Takes, "Line[]", false },
        { Annotated, "List<Line?>", false },
        { Annotated, "Line?[]", false },
        { "and an `Optional<T>` of one of those", "Optional<IReadOnlyCollection<Line>>", false },
        { Others, "IEnumerable<Line>", true },
        { Others, "HashSet<Line>", true },
        { Others, "Dictionary<string, Line>", true },
        { "a multidimensional array", "Line[,]", true },
        { "an array or a list of arrays or lists", "Line[][]", true },
        { "an array or a list of arrays or lists", "List<List<Line>>", true },
        { "an array or a list of anything but such a class", "List<int>", true },
        { "an array or a list of anything but such a class", "Pt[]", true },
        { "an array or a list of anything but such a class", "List<Box<Line>>", true },
        { "alone or as the element of an array or a list", "List<Bad>", true },
        { "alone or as the element of an array or a list", "Bad[]", true },
        { "a class of a referenced assembly", "List<System.Uri>", true },
        { "an `Optional<T>` of any other type", "Optional<List<int>>", true },
        { "a `Clearable<T>`", "Clearable<Pt>", true },
    };

    [Theory(DisplayName = "[UC-025] [APIL-110] each docs claim about the types [Valid] takes is the build outcome of a "
                          + "compiled consumer")]
    [MemberData(nameof(Claims))]
    public void Each_claim_is_what_the_build_does(string phrase, string member, bool refused)
    {
        Assert.Contains(phrase, Paragraph(), Ordinal);
        Assert.Equal(refused, Refuses(member));
    }

    [Theory(DisplayName = "[UC-025] [APIL-110] the docs state the order, the nulls, the size bounds and the index")]
    [InlineData(Sequence)]
    [InlineData("A null collection is skipped and an empty collection passes.")]
    [InlineData(NullElement)]
    [InlineData(Ordered)]
    [InlineData(Once)]
    [InlineData(Bounds)]
    [InlineData("a cycle that goes through an array or a list is left out the same way")]
    public void The_docs_state_the_behaviour(string sentence)
    {
        Assert.Contains(sentence, Paragraph(), Ordinal);
    }

    [Fact(DisplayName = "[UC-025] [APIL-110] the docs state the index in the path, from 0 and counting a null element")]
    public void The_docs_state_the_index()
    {
        var doc = Regex.Replace(File.ReadAllText(LibraryTree.Path("docs", "diagnostics.md")), @"\s+", " ");

        Assert.Contains(
            "A `[Valid]` member that is a collection adds the index of the element, counted from 0 and counting a null "
            + "element, in brackets after its name: `lines[2].name is needed` from `Validate` and "
            + "`the_items[2].zip_code is needed` on a REST body.", doc, Ordinal);
    }

    [Fact(DisplayName = "[UC-025] [APIL-110] the docs state which collections of an MCP body are bound, as the build "
                        + "outcome pins them")]
    public void The_docs_state_the_mcp_binding()
    {
        Assert.Contains(
            "In the body of an MCP tool a `List<T>` or an `IReadOnlyList<T>` of positional records is bound and each "
            + "element is checked (`entries[2].name is needed`), and an array or an `IReadOnlyCollection<T>` of them "
            + "is not bound and is `APILITE007`. A JSON null element of such a list is accepted when the element is "
            + "annotated as nullable (`List<Entry?>`) and the action receives it as null, and it is refused by the "
            + "binder when the element is not. An element that is a collection of the framework "
            + "(`List<List<string>>`) or a nullable of a built-in value (`List<int?>`) is not bound and is "
            + "`APILITE007`, and a positional record of the host that implements `IEnumerable<T>` is bound like a "
            + "record that does not.", Tail(), Ordinal);
    }

    private static string Tail()
    {
        var doc = Regex.Replace(File.ReadAllText(LibraryTree.Path("docs", "diagnostics.md")), @"\s+", " ");
        return doc[doc.IndexOf("whose validator is not called.", Ordinal)..];
    }

    [Theory(DisplayName = "[UC-025] [APIL-110] the attribute remarks state what the probes above show")]
    [InlineData("It may also be a <c>T[]</c>, a <c>List&lt;T&gt;</c>, an <c>IReadOnlyList&lt;T&gt;</c> or an "
                + "<c>IReadOnlyCollection&lt;T&gt;</c> of such a class, or an <c>Optional&lt;T&gt;</c> of one of "
                + "those: each element is checked in index order, a null collection is skipped, a null element is "
                + "skipped when the element is annotated as nullable and refused when it is not, and a "
                + "<c>{Field}</c> placeholder of an element's rule names the index of the element "
                + "(<c>items[2].name</c>). An element is evaluated once, and <c>[MinItems]</c> and <c>[MaxItems]</c> "
                + "are checked before the elements whatever the order of the attributes.")]
    [InlineData("is not cascaded: every <c>[Valid]</c> member on the cycle is left out, through a collection too.")]
    public void The_remarks_state_the_behaviour(string sentence)
    {
        var text = File.ReadAllText(LibraryTree.Path("src", "Neemle.ApiLite.Runtime", "ValidAttribute.cs"));

        Assert.Contains(sentence, Regex.Replace(text.Replace("///", ""), @"\s+", " "), Ordinal);
    }
}
