using System.Reflection;
using Xunit;
using static System.StringComparison;
using static Neemle.ApiLite.Tests.ValidationNestedCollectionFixture;
using static Neemle.ApiLite.Tests.ValidationNestedFixture;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationNestedCollectionNullTests
{
    private const string Nulls = """
        public sealed class MaybeArray { [Valid] public Line?[]? Lines { get; set; } }
        public sealed class MaybeList { [Valid] public List<Line?>? Lines { get; set; } }
        public sealed class MaybeReadOnly { [Valid] public IReadOnlyList<Line?>? Lines { get; set; } }
        public sealed class MaybeCollection { [Valid] public IReadOnlyCollection<Line?>? Lines { get; set; } }
        public sealed class MaybeOptional { [Valid] public Optional<List<Line?>> Lines { get; set; } }
        public sealed class Cell { [Required(ErrorMessage = "{Field} is needed")] public string? Name { get; set; } }
        public sealed class Row { [Valid] public List<Cell>? Cells { get; set; } }
        public sealed class Grid { [Valid] public List<Row>? Rows { get; set; } }
        public sealed class Cube { [Valid] public List<Grid>? Grids { get; set; } }
        public sealed class Tree
        {
            [Required(ErrorMessage = "{Field} is needed")] public string? Id { get; set; }
            [Valid] public List<Tree>? Children { get; set; }
        }
        public sealed class Twig
        {
            [Required] public string? Id { get; set; }
            [Valid] public List<Twig?>? Children { get; set; }
        }
        public sealed class Hold { [Valid] public List<Plain>? Items { get; set; } }
        public sealed class Outer { [Valid] public List<Hold>? Holds { get; set; } }
        public static class Marks { public static bool Reject(List<Line>? lines) => false; }
        public sealed class ElementsFirst
        {
            [Valid, Check(typeof(Marks), "Reject", ErrorMessage = "rejected")] public List<Line>? Lines { get; set; }
        }
        public sealed class MethodFirst
        {
            [Check(typeof(Marks), "Reject", ErrorMessage = "rejected"), Valid] public List<Line>? Lines { get; set; }
        }
        #nullable disable
        public sealed class Oblivious { [Valid] public List<Line> Lines { get; set; } }
        #nullable restore
        """;

    private static readonly Lazy<ValidationNestedFixture.Built> Fixture = new(() => Build(Types + Nulls));

    private static readonly Lazy<Assembly> Loaded = new(() => Fixture.Value.Load());

    private static Assembly A => Loaded.Value;

    private static object Good => Line(A, "n");

    private static object Maybe(string type, string kind, params object?[] lines) =>
        New(A, type, ("Lines", Items(A, kind, "Line", lines)));

    private static object Cells(params object?[] cells) => New(A, "Row", ("Cells", Items(A, "ListOf", "Cell", cells)));

    private static object Rows(params object?[] rows) => New(A, "Grid", ("Rows", Items(A, "ListOf", "Row", rows)));

    private static object Grids(params object?[] grids) => New(A, "Cube", ("Grids", Items(A, "ListOf", "Grid", grids)));

    private static object Cell(string? name) => New(A, "Cell", ("Name", name));

    private static object Optioned(params object?[] lines)
    {
        var list = Items(A, "ListOf", "Line", lines);
        return typeof(Optional<>).MakeGenericType(list.GetType()).GetMethod("Of")!.Invoke(null, [list])!;
    }

    [Theory(DisplayName = "[UC-025] [APIL-110 AC2] a null element of a nullable element type is skipped and takes "
                          + "its place in the index")]
    [InlineData("MaybeArray", "ArrayOf")]
    [InlineData("MaybeList", "ListOf")]
    [InlineData("MaybeReadOnly", "ListOf")]
    [InlineData("MaybeCollection", "CollectionOf")]
    public void A_null_element_of_a_nullable_type_is_skipped(string type, string kind)
    {
        Assert.Null(One(A, Maybe(type, kind, null, Good, null)));
        Assert.Equal("lines[3].name is needed", One(A, Maybe(type, kind, null, Good, null, Line(A, null))));
    }

    [Theory(DisplayName = "[UC-025] [APIL-110 AC2] a null element of a non-nullable element type is refused with its "
                          + "runtime index")]
    [InlineData("ArrayOf")]
    [InlineData("ListOf")]
    [InlineData("ReadOnlyListOf")]
    [InlineData("CollectionOf")]
    public void A_null_element_of_a_non_nullable_type_is_refused(string container)
    {
        Assert.Equal("lines[1] must not be null", One(A, Holding(A, container, Good, null)));
        Assert.Equal("lines[0] must not be null", One(A, Holding(A, container, null, Good, null)));
        Assert.Null(One(A, Holding(A, container, Good, Good)));
    }

    [Theory(DisplayName = "[UC-025] [APIL-110 AC2] the first element that is refused answers, null or invalid")]
    [InlineData("ListOf")]
    [InlineData("CollectionOf")]
    public void The_first_refused_element_answers(string container)
    {
        Assert.Equal("lines[0].name is needed", One(A, Holding(A, container, Line(A, null), null)));
        Assert.Equal("lines[0] must not be null", One(A, Holding(A, container, null, Line(A, null))));
        Assert.Equal("lines[1] must not be null", One(A, Holding(A, container, Good, null, Line(A, null))));
    }

    [Fact(DisplayName = "[UC-025] [APIL-110 AC2] the path of a null element nests under the object and the prefix")]
    public void The_path_of_a_null_element_nests()
    {
        var holder = New(A, "Holder", ("Lines", Items(A, "ListOf", "Line", Good, null)));

        Assert.Equal("p.lines[1] must not be null", Two(A, holder, "p."));
        Assert.Equal("inner.lines[1] must not be null", One(A, New(A, "Deep", ("Inner", holder))));
    }

    [Fact(DisplayName = "[UC-025] [APIL-110 AC2] a null element is named at every depth of nested collections")]
    public void A_null_element_is_named_at_every_depth()
    {
        Assert.Equal("cells[1] must not be null", One(A, Cells(Cell("a"), null)));
        Assert.Equal("rows[1] must not be null", One(A, Rows(Cells(Cell("a")), null)));
        Assert.Equal("rows[0].cells[1] must not be null", One(A, Rows(Cells(Cell("a"), null))));
        Assert.Equal("grids[0].rows[0].cells[2] must not be null",
            One(A, Grids(Rows(Cells(Cell("a"), Cell("b"), null)))));
        Assert.Equal("grids[1] must not be null", One(A, Grids(Rows(Cells(Cell("a"))), null)));
        Assert.Null(One(A, Grids(Rows(Cells(Cell("a"))))));
    }

    [Fact(DisplayName = "[UC-025] [APIL-110 AC2] a null element of a holder whose rules name no field still gets the "
                        + "path of the holder")]
    public void A_holder_of_default_texts_still_names_its_null_element_with_the_path()
    {
        var hold = New(A, "Hold", ("Items", Items(A, "ListOf", "Plain", Plain(A, "n"), null)));
        var outer = New(A, "Outer", ("Holds", Items(A, "ListOf", "Hold", hold)));

        Assert.Equal("holds[0].items[1] must not be null", One(A, outer));
    }

    [Fact(DisplayName = "[UC-025] [APIL-110 AC2] a null element is refused where the element type declares no rule "
                        + "of its own")]
    public void A_null_element_of_a_type_without_own_rules_is_refused()
    {
        var items = Items(A, "ListOf", "Wrapped", New(A, "Wrapped"), null);

        Assert.Equal("items[1] must not be null", One(A, New(A, "Reach", ("Items", items))));
    }

    [Fact(DisplayName = "[UC-025] [APIL-110 AC2] a null element is refused where the cascade of the element is left "
                        + "out for a cycle, and the cycle itself is still not followed")]
    public void A_null_element_is_refused_on_a_cycle()
    {
        var bare = New(A, "Tree", ("Id", null));
        var tree = (object? child) => New(A, "Tree", ("Id", "r"), ("Children", Items(A, "ListOf", "Tree", child)));

        Assert.Equal("children[0] must not be null", One(A, tree(null)));
        Assert.Null(One(A, tree(bare)));
        Assert.False(HasTwoArgument(A, "Tree"));
        var twig = New(A, "Twig", ("Id", "r"), ("Children", Items(A, "ListOf", "Twig", new object?[] { null })));
        Assert.Null(One(A, twig));
    }

    [Fact(DisplayName = "[UC-025] [APIL-110 AC2] an element declared where nullable reference types are disabled is "
                        + "not nullable")]
    public void An_oblivious_element_is_refused_when_null()
    {
        var list = Items(A, "ListOf", "Line", Good, null);

        Assert.Equal("lines[1] must not be null", One(A, New(A, "Oblivious", ("Lines", list))));
    }

    [Fact(DisplayName = "[UC-025] [APIL-110 AC9] a null element of an Optional list is refused as of a plain one")]
    public void An_optional_list_judges_a_null_element_the_same_way()
    {
        Assert.Equal("lines[1] must not be null", One(A, New(A, "Maybe", ("Lines", Optioned(Good, null)))));
        Assert.Null(One(A, New(A, "Maybe", ("Lines", Optioned(Good, Good)))));
    }

    [Fact(DisplayName = "[UC-025] [APIL-110 AC9] an Optional list of nullable elements skips a null one")]
    public void An_optional_list_of_nullable_elements_skips_null()
    {
        Assert.Null(One(A, New(A, "MaybeOptional", ("Lines", Optioned(Good, null, Good)))));
    }

    [Theory(DisplayName = "[UC-025] [APIL-110 AC2] the size bounds run before the elements, null ones included")]
    [InlineData(1, "Lines must have at least 2 items")]
    [InlineData(2, "lines[0] must not be null")]
    public void The_size_bounds_run_before_a_null_element(int count, string expected)
    {
        var list = Items(A, "ListOf", "Line", new object?[count]);

        Assert.Equal(expected, One(A, New(A, "Sized", ("Lines", list))));
    }

    [Fact(DisplayName = "[UC-025] [APIL-110 AC5] a [Check] after [Valid] runs after the elements, one before it first")]
    public void The_other_rules_keep_the_order_of_their_attributes()
    {
        var bad = Items(A, "ListOf", "Line", Line(A, null));
        var good = Items(A, "ListOf", "Line", Good);

        Assert.Equal("lines[0].name is needed", One(A, New(A, "ElementsFirst", ("Lines", bad))));
        Assert.Equal("rejected", One(A, New(A, "ElementsFirst", ("Lines", good))));
        Assert.Equal("rejected", One(A, New(A, "MethodFirst", ("Lines", bad))));
        Assert.Equal("rejected", One(A, New(A, "MethodFirst", ("Lines", good))));
    }

    [Fact(DisplayName = "[SEC][UC-025] [APIL-110 AC4] a nullable element is tested before its validator is called, "
                        + "and a valid element builds no path")]
    public void The_shape_of_a_nullable_element_is_pinned()
    {
        var text = System.Text.RegularExpressions.Regex.Replace(Fixture.Value.Text, @"\s+", "");

        Assert.Contains("__validItemis{}__validHeld&&Validate(__validHeld,PathHole)is{}__validText", text, Ordinal);
        Assert.Contains("(__validItemisnull)", text, Ordinal);
        Assert.Contains("+\"]mustnotbenull\";", text, Ordinal);
    }

    private const string RestSource = """
        #nullable enable
        namespace F
        {
            public class Entry { [Required(ErrorMessage = "{Field} is needed")] public string? Name { get; set; } }
            public class Many { [Valid] public List<Entry>? Items { get; set; } }
            public class Arr { [Valid] public Entry[]? Items { get; set; } }
            public class Ro { [Valid] public IReadOnlyList<Entry>? Items { get; set; } }
            public class Col { [Valid] public IReadOnlyCollection<Entry>? Items { get; set; } }
            public class MaybeMany { [Valid] public List<Entry?>? Items { get; set; } }
            public class MaybeArr { [Valid] public Entry?[]? Items { get; set; } }
            public class MaybeRo { [Valid] public IReadOnlyList<Entry?>? Items { get; set; } }
            public class MaybeCol { [Valid] public IReadOnlyCollection<Entry?>? Items { get; set; } }
            public class Wrap { [Valid] public Optional<List<Entry>> Items { get; set; } }
            public class WrapMaybe { [Valid] public Optional<List<Entry?>> Items { get; set; } }
            [ApiController("")]
            public class C
            {
                [Post("many")] public Task<IResult> A(Many body) => Task.FromResult(Results.Ok());
                [Post("arr")] public Task<IResult> B(Arr body) => Task.FromResult(Results.Ok());
                [Post("ro")] public Task<IResult> C1(Ro body) => Task.FromResult(Results.Ok());
                [Post("col")] public Task<IResult> D(Col body) => Task.FromResult(Results.Ok());
                [Post("maybemany")] public Task<IResult> E(MaybeMany body) => Task.FromResult(Results.Ok());
                [Post("maybearr")] public Task<IResult> F(MaybeArr body) => Task.FromResult(Results.Ok());
                [Post("mayberor")] public Task<IResult> G(MaybeRo body) => Task.FromResult(Results.Ok());
                [Post("maybecol")] public Task<IResult> H(MaybeCol body) => Task.FromResult(Results.Ok());
                [Post("wrap")] public Task<IResult> I(Wrap body) => Task.FromResult(Results.Ok());
                [Post("wrapmaybe")] public Task<IResult> J(WrapMaybe body) => Task.FromResult(Results.Ok());
            }
        }
        """;

    private const string WebContext =
        "namespace F { [JsonSerializable(typeof(Many))] [JsonSerializable(typeof(Arr))] [JsonSerializable(typeof(Ro))] "
        + "[JsonSerializable(typeof(Col))] [JsonSerializable(typeof(MaybeMany))] [JsonSerializable(typeof(MaybeArr))] "
        + "[JsonSerializable(typeof(MaybeRo))] [JsonSerializable(typeof(MaybeCol))] "
        + "[JsonSerializable(typeof(Wrap))] [JsonSerializable(typeof(WrapMaybe))] "
        + "[JsonSourceGenerationOptions(System.Text.Json.JsonSerializerDefaults.Web)] "
        + "public partial class Wire : JsonSerializerContext { } }";

    private static readonly Lazy<Assembly> Lite = new(() => AuthOpenApiRuntime.Build(RestSource));

    private static readonly Lazy<Assembly> Stj = new(
        () => AuthOpenApiRuntime.Build(RestSource, stj: true, declarations: WebContext));

    private static Task<(int Status, string Text)> Post(bool stj, string route, string body) =>
        AuthOpenApiRuntime.Call(stj ? Stj.Value : Lite.Value, route, "POST", body);

    private const string Third = """{"items":[{"name":"x"},null,{"name":"y"}]}""";

    [Theory(DisplayName = "[UC-025] [APIL-110 AC2] REST: a null element of a non-nullable element type is a 400 naming "
                          + "its index, under both JSON modes")]
    [InlineData(false, "many")]
    [InlineData(true, "many")]
    [InlineData(false, "arr")]
    [InlineData(true, "arr")]
    [InlineData(false, "ro")]
    [InlineData(true, "ro")]
    [InlineData(false, "col")]
    [InlineData(true, "col")]
    public async Task REST_a_null_element_of_a_non_nullable_type_is_refused(bool stj, string route)
    {
        Assert.Equal((400, """{"error":"items[1] must not be null"}"""), await Post(stj, route, Third));
        Assert.Equal(
            (400, """{"error":"items[0].name is needed"}"""), await Post(stj, route, """{"items":[{},null]}"""));
        Assert.Equal(200, (await Post(stj, route, """{"items":[{"name":"x"}]}""")).Status);
    }

    [Theory(DisplayName = "[UC-025] [APIL-110 AC2] REST: a null element of a nullable element type is skipped and "
                          + "reaches the action, under both JSON modes")]
    [InlineData(false, "maybemany")]
    [InlineData(true, "maybemany")]
    [InlineData(false, "maybearr")]
    [InlineData(true, "maybearr")]
    [InlineData(false, "mayberor")]
    [InlineData(true, "mayberor")]
    [InlineData(false, "maybecol")]
    [InlineData(true, "maybecol")]
    public async Task REST_a_null_element_of_a_nullable_type_is_skipped(bool stj, string route)
    {
        Assert.Equal(200, (await Post(stj, route, Third)).Status);
        Assert.Equal((400, """{"error":"items[2].name is needed"}"""),
            await Post(stj, route, """{"items":[null,{"name":"x"},{}]}"""));
    }

    [Theory(DisplayName = "[UC-025] [APIL-110 AC2] REST: an Optional list judges a null element as a plain list does "
                          + "on the jsonlite path, and is refused as an invalid body on the stj path")]
    [InlineData(false, "wrap", 400, """{"error":"items[1] must not be null"}""")]
    [InlineData(false, "wrapmaybe", 200, "")]
    [InlineData(true, "wrap", 400, """{"error":"invalid JSON body"}""")]
    [InlineData(true, "wrapmaybe", 400, """{"error":"invalid JSON body"}""")]
    public async Task REST_an_optional_list_judges_a_null_element(bool stj, string route, int status, string text)
    {
        var (got, answer) = await Post(stj, route, Third);

        Assert.Equal(status, got);
        if (text.Length > 0) Assert.Equal(text, answer);
    }

    private static readonly string Basket = McpSource("FxCollection", string.Join("\n",
        "public sealed record Entry(",
        "    [property: Required(ErrorMessage = \"{Field} is needed\")] string? Name = null,",
        "    [property: MaxLength(3)] string? Tag = null,",
        "    [property: Check(typeof(Seen), \"Say\")] string? Note = null);",
        "public static class Seen { " + SayMethod + " }",
        "public sealed record Basket(",
        "    [property: Valid] IReadOnlyList<Entry>? Entries, [property: Valid] List<Entry>? Spares = null,",
        "    [property: Valid] List<Entry?>? Maybes = null, List<Spot>? Spots = null);",
        "public readonly record struct Spot(string? Name = null);",
        "public sealed class ThingController",
        "{",
        McpTool("basket.set"),
        "    public Task<Outcome<Thing>> Set(Basket body) =>",
        "        Task.FromResult(Outcome<Thing>.Ok(new Thing { Seen = \"packed\" }));",
        "}"), true);

    private static (bool Failed, string Text) Mcp(string arguments)
    {
        var result = McpCall(Basket, "FxCollection", "basket.set", arguments);
        return (result.TryGetProperty("isError", out var flag) && flag.GetBoolean(), McpText(result));
    }

    [Theory(DisplayName = "[UC-025] an MCP body whose lists are absent, empty, valid or hold a null of a nullable "
                          + "element type runs the action")]
    [InlineData("""{"entries":[]}""")]
    [InlineData("""{"entries":[{"name":"a"}],"spares":null}""")]
    [InlineData("""{"entries":[{"name":"a"}],"spares":[{"name":"b","tag":"abc"}]}""")]
    [InlineData("""{"entries":[{"name":"a"}],"maybes":[null,{"name":"b"},null]}""")]
    [InlineData("""{"entries":[{"name":"a"}],"maybes":[null]}""")]
    [InlineData("""{"entries":[{"name":"a"}],"spots":[{"name":"x"},{}]}""")]
    public void Mcp_a_valid_list_runs_the_action(string arguments)
    {
        Assert.Equal((false, "packed"), Mcp(arguments));
    }

    [Theory(DisplayName = "[SEC][UC-025] an MCP list refuses a null element of a non-nullable type with the binder's "
                          + "text, ahead of an earlier invalid element, and a non-object element of a nullable one")]
    [InlineData("""{"entries":[{"name":"a"},null]}""", "entries[1] is a null")]
    [InlineData("""{"entries":[{}],"spares":[null]}""", "spares[0] is a null")]
    [InlineData("""{"entries":[{"name":"a"}],"maybes":[1]}""", "maybes[0] is a number")]
    [InlineData("""{"entries":[{"name":"a"}],"spots":[{"name":"x"},null]}""", "spots[1] is a null")]
    [InlineData("""{"entries":[{"name":"a"}],"spots":[3]}""", "spots[0] is a number")]
    [InlineData("""{"entries":[{"name":"a"}],"maybes":[null,"x"]}""", "maybes[1] is a string")]
    public void Mcp_a_null_or_foreign_element_is_refused_by_the_binder(string arguments, string message)
    {
        var (failed, text) = Mcp(arguments);

        Assert.True(failed, text);
        Assert.Contains(message, text, Ordinal);
        Assert.Contains("must be an object", text, Ordinal);
    }

    [Theory(DisplayName = "[SEC][UC-025] an MCP body with an invalid element is a tool error naming its runtime index")]
    [InlineData("""{"entries":[{"name":"a"}],"maybes":[null,{}]}""", "maybes[1].name is needed")]
    [InlineData("""{"entries":[{"name":"a"},{"name":"b","note":"x\u0001y"}]}""", "unknown sku x\u0001y")]
    [InlineData("""{"entries":[{"name":"a"},{"name":"b"},{}]}""", "entries[2].name is needed")]
    [InlineData("""{"entries":[{"name":"a"}],"spares":[{"name":"b"},{"name":"c","tag":"long"}]}""",
        "Tag must be at most 3 characters")]
    public void Mcp_an_invalid_element_is_refused_with_its_index(string arguments, string message)
    {
        var (failed, text) = Mcp(arguments);

        Assert.True(failed, text);
        Assert.Contains(message, text, Ordinal);
        Assert.DoesNotContain("packed", text, Ordinal);
    }
}
