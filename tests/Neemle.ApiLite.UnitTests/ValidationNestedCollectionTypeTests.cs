using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;
using static Neemle.ApiLite.Tests.ValidationNestedFixture;
using static Neemle.ApiLite.Tests.ValidationWatchdog;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationNestedCollectionTypeTests
{
    private const string Shared = """
        public sealed class Line { [Required] public string? Name { get; set; } }
        public sealed class Bad { public string? N { get; set; } }
        public struct Pt { [Required] public string? P { get; set; } }
        public interface IRule { string? A { get; } }
        public sealed class Box<T> { [Required] public string? B { get; set; } }
        public abstract class Abs { [Required] public string? A { get; set; } }
        public sealed record Rec([property: Required] string R);
        public sealed class Shell { public sealed class Inner { [Required] public string? Id { get; set; } } }
        """;

    private const string Collections = "System.Collections.ObjectModel.";

    private static Built Hosted(string member) =>
        Build(Shared + "public sealed class Host { [Valid] public " + member + " Member { get; set; } }");

    public static TheoryData<string> Refused => new()
    {
        "IEnumerable<Line>", "ICollection<Line>", "IList<Line>", "ISet<Line>", "HashSet<Line>",
        "Dictionary<string, Line>", "IReadOnlyDictionary<string, Line>", "Line[][]", "Line[,]", "List<List<Line>>",
        "List<Optional<Line>>", "List<Line[]>", "List<int>", "List<string>", "List<object>", "List<Pt>", "List<Pt?>",
        "List<IRule>", "List<Box<Line>>", Collections + "Collection<Line>", Collections + "ReadOnlyCollection<Line>",
        "Optional<IEnumerable<Line>>", "Optional<List<int>>", "Optional<Line[][]>", "Optional<List<List<Line>>>",
        "Optional<List<Optional<Line>>>", "Optional<Optional<List<Line>>>", "List<Bad>", "Bad[]", "List<System.Uri>",
        "IReadOnlyList<Bad>", "IReadOnlyCollection<System.Uri>",
    };

    public static TheoryData<string> Taken => new()
    {
        "Line[]", "Line?[]", "Line[]?", "List<Line>", "List<Line?>", "IReadOnlyList<Line>",
        "IReadOnlyCollection<Line>", "Optional<Line[]>", "Optional<List<Line>>", "Optional<IReadOnlyList<Line>>",
        "Optional<IReadOnlyCollection<Line>>", "List<Rec>", "List<Shell.Inner>", "List<Abs>", "List<Line>?",
        "Optional<Line?[]>",
    };

    [Theory(DisplayName = "[UC-025] [Valid] on a collection or a type it does not take is one APILITE042, no cascade")]
    [MemberData(nameof(Refused))]
    public void A_type_the_marker_does_not_take_is_refused(string member)
    {
        var built = RunWithWatchdog(() => Hosted(member));

        var found = Assert.Single(built.Findings("APILITE042"));
        Assert.Equal(DiagnosticSeverity.Error, found.Severity);
        Assert.StartsWith("The [Valid] on 'Member' cannot check a member of type '", found.GetMessage(), Ordinal);
        Assert.DoesNotContain("__valid", built.Text, Ordinal);
        Assert.DoesNotContain("Probe.Host", built.Text, Ordinal);
    }

    [Theory(DisplayName = "[UC-025] [Valid] on an array or a list of a target, or an Optional of one, cascades")]
    [MemberData(nameof(Taken))]
    public void A_collection_of_a_target_cascades(string member)
    {
        var built = RunWithWatchdog(() => Hosted(member));

        Assert.Empty(built.Run.Diagnostics);
        Assert.Contains("__validAt", built.Text, Ordinal);
        Assert.NotNull(built.Load());
    }

    [Fact(DisplayName = "[UC-025] a list of a class with no checked rule names the element and the reason")]
    public void A_list_of_a_class_without_a_rule_names_the_element()
    {
        var text = Assert.Single(Hosted("List<Bad>").Findings("APILITE042")).GetMessage();

        Assert.Contains("'Bad' is not one: it declares no validation rule that is checked)", text, Ordinal);
        Assert.Contains("or an array or a list of one", text, Ordinal);
        Assert.EndsWith("or remove [Valid] and check the nested value in the action.", text, Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-025] a list nested sixty deep is refused at once, with no hang")]
    public void A_deeply_nested_list_is_refused_without_a_hang()
    {
        var member = string.Concat(Enumerable.Repeat("List<", 60)) + "Line" + new string('>', 60);

        var built = RunWithWatchdog(() => Hosted(member));

        Assert.Single(built.Findings("APILITE042"));
    }

    private const string Chain = """
        public sealed class Leaf { [Required(ErrorMessage = "{Field} is needed")] public string? Id { get; set; } }
        public sealed class Mid { [Valid] public Leaf[]? Leaves { get; set; } }
        public sealed class Outer { [Valid] public List<Mid>? Mids { get; set; } }
        public sealed class Bare { public string? N { get; set; } }
        public sealed class Dead { [Valid] public List<Bare>? Bares { get; set; } }
        public sealed class Hull { [Valid] public List<Dead>? Deads { get; set; } }
        """;

    [Fact(DisplayName = "[UC-025] the element is an edge of the graph: a chain of collections reaches its rule, "
                        + "and the path carries both indexes")]
    public void A_chain_of_collections_is_a_graph()
    {
        var built = RunWithWatchdog(() => Build(Chain));
        var walked = ValidTargets.Walk(built.Source.GetTypeByMetadataName("Probe.Outer")!, built.Source.Assembly);

        Assert.Equal(["Probe.Leaf", "Probe.Mid", "Probe.Outer"], walked.Select(t => t.ToDisplayString()).Order());
        var assembly = built.Load();
        var mid = New(assembly, "Mid", ("Leaves", Array(assembly, "Leaf", New(assembly, "Leaf", ("Id", "x")),
            New(assembly, "Leaf", ("Id", null)))));
        var outer = New(assembly, "Outer", ("Mids", List(assembly, "Mid", New(assembly, "Mid"), mid)));
        Assert.Equal("mids[1].leaves[1].id is needed", One(assembly, outer));
    }

    [Fact(DisplayName = "[UC-025] a collection whose element reaches no rule is dead all the way up")]
    public void A_dead_collection_is_refused_on_each_edge()
    {
        var built = RunWithWatchdog(() => Build(Chain));

        var refused = built.Findings("APILITE042").Select(f => f.GetMessage()).ToArray();
        Assert.Equal(2, refused.Length);
        Assert.Contains(refused, text => text.StartsWith("The [Valid] on 'Bares'", Ordinal));
        Assert.Contains(refused, text => text.StartsWith("The [Valid] on 'Deads'", Ordinal));
    }

    private static object Array(System.Reflection.Assembly assembly, string type, params object[] items)
    {
        var array = System.Array.CreateInstance(assembly.GetType("Probe." + type)!, items.Length);
        for (var i = 0; i < items.Length; i++) array.SetValue(items[i], i);
        return array;
    }

    private static object List(System.Reflection.Assembly assembly, string type, params object[] items)
    {
        var list = Activator.CreateInstance(typeof(List<>).MakeGenericType(assembly.GetType("Probe." + type)!))!;
        foreach (var item in items) list.GetType().GetMethod("Add")!.Invoke(list, [item]);
        return list;
    }
}
