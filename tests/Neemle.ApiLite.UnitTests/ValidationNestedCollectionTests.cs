using System.Reflection;
using Xunit;
using static System.StringComparison;
using static Neemle.ApiLite.Tests.ValidationNestedCollectionFixture;
using static Neemle.ApiLite.Tests.ValidationNestedFixture;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationNestedCollectionTests
{
    private static readonly Lazy<Built> Fixture = new(() => Build(Types));

    private static readonly Lazy<Assembly> Loaded = new(() => Fixture.Value.Load());

    private static Assembly A => Loaded.Value;

    private static object Good => Line(A, "n");

    private static object Held() => New(A, "Holder", ("Lines", Items(
        A, "ListOf", "Line", Good, Good, Line(A, null))));

    [Theory(DisplayName = "[UC-025] each accepted collection type refuses the third element, with its runtime index")]
    [InlineData("ArrayOf")]
    [InlineData("ListOf")]
    [InlineData("ReadOnlyListOf")]
    [InlineData("CollectionOf")]
    public void The_third_element_is_refused_with_its_index(string container)
    {
        var body = Holding(A, container, Good, Good, Line(A, null));

        Assert.Equal("lines[2].name is needed", One(A, body));
        Assert.Equal("p.lines[2].name is needed", Two(A, Held(), "p."));
    }

    [Theory(DisplayName = "[UC-025] the first refused element decides, whatever follows it")]
    [InlineData("ArrayOf")]
    [InlineData("ListOf")]
    [InlineData("ReadOnlyListOf")]
    [InlineData("CollectionOf")]
    public void The_first_refused_element_decides(string container)
    {
        var body = Holding(A, container, Good, Line(A, "n", "toolong"), Line(A, null), Line(A, null));

        Assert.Equal("lines[1].code is too long", One(A, body));
    }

    [Theory(DisplayName = "[UC-025] within one element the rules keep declaration order")]
    [InlineData("ArrayOf")]
    [InlineData("CollectionOf")]
    public void An_element_keeps_its_rule_order(string container)
    {
        var body = Holding(A, container, Line(A, null, "toolong"));

        Assert.Equal("lines[0].name is needed", One(A, body));
    }

    [Theory(DisplayName = "[UC-025] a null element is skipped, and it still takes its place in the index")]
    [InlineData("ArrayOf")]
    [InlineData("ListOf")]
    [InlineData("ReadOnlyListOf")]
    [InlineData("CollectionOf")]
    public void A_null_element_is_skipped_and_counted(string container)
    {
        Assert.Null(One(A, Holding(A, container, null, Good, null)));
        Assert.Equal("lines[3].name is needed", One(A, Holding(A, container, null, Good, null, Line(A, null))));
    }

    [Theory(DisplayName = "[UC-025] a null collection and an empty one pass")]
    [InlineData("ArrayOf")]
    [InlineData("ListOf")]
    [InlineData("ReadOnlyListOf")]
    [InlineData("CollectionOf")]
    public void A_null_or_empty_collection_passes(string container)
    {
        Assert.Null(One(A, New(A, container)));
        Assert.Null(One(A, Holding(A, container)));
    }

    [Theory(DisplayName = "[UC-025] the size bounds run before the elements, in either attribute order")]
    [InlineData("Sized", 1, "Lines must have at least 2 items")]
    [InlineData("SizedAfter", 1, "Lines must have at least 2 items")]
    [InlineData("Sized", 2, "lines[0].name is needed")]
    [InlineData("SizedAfter", 2, "lines[0].name is needed")]
    [InlineData("Capped", 2, "Lines must have at most 1 items")]
    [InlineData("Capped", 1, "lines[0].name is needed")]
    public void The_size_bounds_run_first(string type, int count, string expected)
    {
        var lines = Enumerable.Range(0, count).Select(_ => Line(A, null)).ToArray<object?>();
        var list = Items(A, type == "Capped" ? "ReadOnlyListOf" : "ListOf", "Line", lines);

        Assert.Equal(expected, One(A, New(A, type, ("Lines", list))));
    }

    [Fact(DisplayName = "[UC-025] the size bounds of an Optional list run before its elements, once it is present")]
    public void The_size_bounds_of_an_optional_list_run_first()
    {
        var wrapper = typeof(Optional<>).MakeGenericType(typeof(List<>).MakeGenericType(A.GetType("Probe.Line")!));
        var make = wrapper.GetMethod("Of")!;
        object Of(params object?[] lines) => make.Invoke(null, [Items(A, "ListOf", "Line", lines)])!;

        Assert.Equal("Lines must have at least 2 items", One(A, New(A, "SizedMaybe", ("Lines", Of(Line(A, null))))));
        Assert.Equal(
            "lines[0].name is needed", One(A, New(A, "SizedMaybe", ("Lines", Of(Line(A, null), Good)))));
    }

    [Theory(DisplayName = "[UC-025] an Optional list: absent, null and empty skip, a present refused element refuses")]
    [InlineData("absent", null)]
    [InlineData("null", null)]
    [InlineData("empty", null)]
    [InlineData("valid", null)]
    [InlineData("invalid", "lines[1].name is needed")]
    public void An_optional_list_goes_through_the_presence_helper(string state, string? expected)
    {
        var list = state switch
        {
            "empty" => Items(A, "ListOf", "Line"),
            "valid" => Items(A, "ListOf", "Line", Good, Good),
            "invalid" => Items(A, "ListOf", "Line", Good, Line(A, null)),
            _ => null,
        };
        var wrapper = typeof(Optional<>).MakeGenericType(typeof(List<>).MakeGenericType(A.GetType("Probe.Line")!));
        var field = state == "absent"
            ? wrapper.GetProperty("Absent")!.GetValue(null)!
            : wrapper.GetMethod("Of")!.Invoke(null, [list])!;

        Assert.Equal(expected, One(A, New(A, "Maybe", ("Lines", field))));
    }

    [Fact(DisplayName = "[UC-025] the path of an element nests under the path of the object that holds the list")]
    public void The_path_nests()
    {
        var lines = Items(A, "ListOf", "Line", Good, Line(A, null));
        var holder = New(A, "Holder", ("Lines", lines));

        Assert.Equal("inner.lines[1].name is needed", One(A, New(A, "Deep", ("Inner", holder))));
        Assert.Equal("x.lines[1].name is needed", Two(A, holder, "x."));
    }

    [Fact(DisplayName = "[UC-025] an element of default texts says no path, whatever its index")]
    public void Default_texts_carry_no_path()
    {
        var items = Items(A, "ListOf", "Plain", Plain(A, "n"), Plain(A, null));
        var notes = Items(A, "CollectionOf", "Plain", Plain(A, "n"), Plain(A, null));

        Assert.Equal("Name is required", One(A, New(A, "Plains", ("Items", items))));
        Assert.Equal("Name is required", One(A, New(A, "Notes", ("Items", notes))));
    }

    [Fact(DisplayName = "[UC-025] an element whose only {Field} is in a nested object still gets the path")]
    public void A_field_in_a_nested_object_of_an_element_gets_the_path()
    {
        var wrapped = New(A, "Wrapped", ("Only", Line(A, null)));
        var items = Items(A, "ListOf", "Wrapped", New(A, "Wrapped"), wrapped);

        Assert.Equal("items[1].only.name is needed", One(A, New(A, "Reach", ("Items", items))));
    }

    [Fact(DisplayName = "[UC-025] an element is checked by its declared type, not the extra rules of a derived one")]
    public void An_element_is_checked_by_its_declared_type()
    {
        var tall = New(A, "Heir", ("Id", "i"), ("Code", "toolong"));
        var bare = New(A, "Heir", ("Id", null), ("Code", "ok"));

        Assert.Null(One(A, New(A, "Kin", ("Members", Items(A, "ListOf", "Basis", tall)))));
        Assert.Equal("Id is required", One(A, New(A, "Kin", ("Members", Items(A, "ListOf", "Basis", bare)))));
    }

    [Fact(DisplayName = "[UC-025] the one-argument form equals the empty prefix for a type holding a list")]
    public void The_one_argument_form_equals_the_empty_prefix()
    {
        var holder = New(A, "Holder", ("Lines", Items(A, "ListOf", "Line", Good, Line(A, null))));

        Assert.Equal(One(A, holder), Two(A, holder, ""));
        Assert.True(HasTwoArgument(A, "Holder"));
        Assert.False(HasTwoArgument(A, "ListOf"));
    }

    [Fact(DisplayName = "[SEC][UC-025] the loop is an index loop, a foreach only for IReadOnlyCollection, and no LINQ")]
    public void The_emitted_shape_is_a_loop_without_linq()
    {
        var text = Squeezed(Fixture.Value.Text);

        Assert.Contains(Squeezed("for (var __validAt = 0; __validAt < __valid.Length; __validAt++)"), text, Ordinal);
        Assert.Contains(Squeezed("for (var __validAt = 0; __validAt < __valid.Count; __validAt++)"), text, Ordinal);
        Assert.Equal(2, Count(text, "foreach("));
        Assert.Equal(2, Count(text, Squeezed("foreach (var __validEach in __valid)")));
        Assert.DoesNotContain("Linq", text, Ordinal);
        Assert.All(
            [".ToArray(", ".ToList(", ".Select(", ".Where(", ".Any(", ".Cast<", ".OfType<", ".Count()", ".Skip("],
            call => Assert.DoesNotContain(call, text, Ordinal));
    }

    [Fact(DisplayName = "[UC-025] the index is written with the invariant culture and between the brackets")]
    public void The_index_is_formatted_invariantly()
    {
        var text = Squeezed(Fixture.Value.Text);
        var index = "__validAt.ToString(global::System.Globalization.CultureInfo.InvariantCulture)";

        Assert.Contains(Squeezed("path + \"lines[\" + " + index + " + \"].\""), text, Ordinal);
        Assert.Contains(Squeezed("Validate(__validItem, \"lines[\" + " + index + " + \"].\")"), text, Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-025] an element of default texts is called with no path built, one of {Field} texts "
                        + "is validated bare first and called with its path only when it is refused")]
    public void The_path_is_built_only_for_a_refused_element()
    {
        var text = Squeezed(Fixture.Value.Text);

        Assert.Contains(Squeezed("Validate(__validItem) is { } __validText"), text, Ordinal);
        Assert.Contains(Squeezed("Validate(__validItem) is { } __validFirst"), text, Ordinal);
        Assert.Contains(Squeezed("return Validate(__validItem, \"lines[\" + __validAt.ToString("), text, Ordinal);
        Assert.Contains(Squeezed("?? __validFirst;"), text, Ordinal);
    }

    private static string Squeezed(string text) => System.Text.RegularExpressions.Regex.Replace(text, @"\s+", "");

    private static int Count(string text, string part) => text.Split(part).Length - 1;
}
