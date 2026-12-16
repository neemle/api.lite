using System.Reflection;
using Xunit;
using static Neemle.ApiLite.Tests.ValidationNestedCollectionFixture;
using static Neemle.ApiLite.Tests.ValidationNestedFixture;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationNestedCollectionSecurityTests
{
    private const int Huge = 100_000;

    private const long Ceiling = 4096;

    private const string Source = """
        public static class Counter
        {
            public static int Calls;
            public static bool Fine(string? value) { Calls++; return value != "bad"; }
        }
        public sealed class Bare { [Check(typeof(Counter), "Fine")] public string? Name { get; set; } }
        public sealed class Spot
        {
            [Check(typeof(Counter), "Fine", ErrorMessage = "{Field} is bad")] public string? Name { get; set; }
        }
        public sealed class BareArray { [Valid] public Bare[]? Items { get; set; } }
        public sealed class BareList { [Valid] public List<Bare>? Items { get; set; } }
        public sealed class BareReadOnly { [Valid] public IReadOnlyList<Bare>? Items { get; set; } }
        public sealed class BareCollection { [Valid] public IReadOnlyCollection<Bare>? Items { get; set; } }
        public sealed class SpotArray { [Valid] public Spot[]? Items { get; set; } }
        public sealed class SpotList { [Valid] public List<Spot>? Items { get; set; } }
        public sealed class SpotReadOnly { [Valid] public IReadOnlyList<Spot>? Items { get; set; } }
        public sealed class SpotCollection { [Valid] public IReadOnlyCollection<Spot>? Items { get; set; } }
        """;

    private static readonly Lazy<Assembly> Loaded = new(() => Build(Source).Load());

    public static TheoryData<string, string, string> Shapes()
    {
        var data = new TheoryData<string, string, string>();
        foreach (var element in new[] { "Bare", "Spot" })
            foreach (var container in new[] { "Array", "List", "ReadOnly", "Collection" })
                data.Add(element + container, element, container + "Of");
        return data;
    }

    private static object Body(string type, string element, string container, object?[] items) =>
        New(Loaded.Value, type, ("Items", Items(Loaded.Value, container, element, items)));

    private static FieldInfo Calls => Loaded.Value.GetType("Probe.Counter")!.GetField("Calls")!;

    private static object Element(string element, string? name) => New(Loaded.Value, element, ("Name", name));

    private static long Allocated(object body)
    {
        One(Loaded.Value, body);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var answer = One(Loaded.Value, body);
        var spent = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Null(answer);
        return spent;
    }

    [Theory(DisplayName = "[SEC][UC-025] a hundred thousand valid elements validate without error and without an "
                          + "allocation that grows with them")]
    [MemberData(nameof(Shapes))]
    public void A_huge_valid_list_allocates_nothing_per_element(string type, string element, string container)
    {
        var good = Element(element, "ok");
        var body = Body(type, element, container, Enumerable.Repeat<object?>(good, Huge).ToArray());
        Calls.SetValue(null, 0);

        var spent = Allocated(body);

        Assert.Equal(2 * Huge, (int)Calls.GetValue(null)!);
        Assert.True(spent < Ceiling, $"{type} allocated {spent} bytes for {Huge} elements");
    }

    [Theory(DisplayName = "[SEC][UC-025] an invalid first element ends the run: the other elements are not looked at")]
    [MemberData(nameof(Shapes))]
    public void An_invalid_first_element_short_circuits(string type, string element, string container)
    {
        var items = Enumerable.Repeat<object?>(Element(element, "ok"), Huge).ToArray();
        items[0] = Element(element, "bad");
        Calls.SetValue(null, 0);

        var answer = One(Loaded.Value, Body(type, element, container, items));

        Assert.Equal(element == "Spot" ? "items[0].name is bad" : "Name is not valid", answer);
        Assert.Equal(element == "Spot" ? 2 : 1, (int)Calls.GetValue(null)!);
    }

    [Theory(DisplayName = "[SEC][UC-025] a refused element in the middle of a hundred thousand ends the run at it")]
    [InlineData("BareList", "Bare", "ListOf", 50_000)]
    [InlineData("SpotArray", "Spot", "ArrayOf", 99_999)]
    public void A_late_refusal_names_its_index(string type, string element, string container, int at)
    {
        var items = Enumerable.Repeat<object?>(Element(element, "ok"), Huge).ToArray();
        items[at] = Element(element, "bad");

        var answer = One(Loaded.Value, Body(type, element, container, items));

        Assert.Equal(element == "Spot" ? $"items[{at}].name is bad" : "Name is not valid", answer);
    }
}
