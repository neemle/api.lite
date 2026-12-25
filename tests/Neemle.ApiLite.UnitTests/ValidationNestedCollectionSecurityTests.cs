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
        Assert.Equal(1, (int)Calls.GetValue(null)!);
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

    private const string OnceSource = """
        #nullable enable
        namespace F
        {
            public static class Seen
            {
                public static int Calls;
                public static int Firsts;
                public static HashSet<string> Codes = new();
                public static bool Fine(string? value) { Calls++; return value != "bad"; }
                public static bool Unique(string? value) => value is null || Codes.Add(value);
                public static bool Flaky(string? value) => Firsts++ > 0;
            }
            public class Cell
            {
                [Check(typeof(Seen), "Fine", ErrorMessage = "{Field} is bad")] public string? Name { get; set; }
            }
            public class Row { [Valid] public List<Cell>? Cells { get; set; } }
            public class Grid { [Valid] public List<Row>? Rows { get; set; } }
            public class Cube { [Valid] public List<Grid>? Grids { get; set; } }
            public class Entry
            {
                [Check(typeof(Seen), "Unique", ErrorMessage = "{Field} is taken")] public string? Code { get; set; }
                [Required(ErrorMessage = "{Field} is needed")] public string? Qty { get; set; }
            }
            public class Rows { [Valid] public List<Entry>? Items { get; set; } }
            public class Shaky
            {
                [Check(typeof(Seen), "Flaky", ErrorMessage = "{Field} is flaky")] public string? Tag { get; set; }
            }
            public class Flk { [Valid] public List<Shaky>? Items { get; set; } }
            [ApiController("")]
            public class C
            {
                [Post("l1")] public Task<IResult> A(Row body) => Task.FromResult(Results.Ok());
                [Post("l2")] public Task<IResult> B(Grid body) => Task.FromResult(Results.Ok());
                [Post("l3")] public Task<IResult> D(Cube body) => Task.FromResult(Results.Ok());
                [Post("rows")] public Task<IResult> E(Rows body) => Task.FromResult(Results.Ok());
                [Post("flk")] public Task<IResult> F(Flk body) => Task.FromResult(Results.Ok());
            }
        }
        """;

    private const string OnceContext =
        "namespace F { [JsonSerializable(typeof(Row))] [JsonSerializable(typeof(Grid))] "
        + "[JsonSerializable(typeof(Cube))] [JsonSerializable(typeof(Rows))] [JsonSerializable(typeof(Flk))] "
        + "[JsonSourceGenerationOptions(System.Text.Json.JsonSerializerDefaults.Web)] "
        + "public partial class Wire : JsonSerializerContext { } }";

    private const string Deep = """{"grids":[{"rows":[{"cells":[{"name":"bad"}]}]}]}""";

    private static readonly Lazy<Assembly> OnceLite = new(() => AuthOpenApiRuntime.Build(OnceSource));

    private static readonly Lazy<Assembly> OnceStj = new(
        () => AuthOpenApiRuntime.Build(OnceSource, stj: true, declarations: OnceContext));

    private static async Task<(int Status, string Text, int Calls)> Once(bool stj, string route, string body)
    {
        var assembly = stj ? OnceStj.Value : OnceLite.Value;
        var seen = assembly.GetType("F.Seen")!;
        seen.GetField("Calls")!.SetValue(null, 0);
        seen.GetField("Firsts")!.SetValue(null, 0);
        ((HashSet<string>)seen.GetField("Codes")!.GetValue(null)!).Clear();
        var (status, text) = await AuthOpenApiRuntime.Call(assembly, route, "POST", body);
        return (status, text, (int)seen.GetField("Calls")!.GetValue(null)!);
    }

    [Theory(DisplayName = "[SEC][UC-025] [APIL-110 AC11] a refused element is evaluated once, with its whole path, at "
                          + "one, two and three levels of collections, under both JSON modes")]
    [InlineData(false, "l1", """{"cells":[{"name":"bad"},{"name":"ok"}]}""", "cells[0].name is bad")]
    [InlineData(true, "l1", """{"cells":[{"name":"bad"},{"name":"ok"}]}""", "cells[0].name is bad")]
    [InlineData(false, "l2", """{"rows":[{"cells":[{"name":"bad"}]}]}""", "rows[0].cells[0].name is bad")]
    [InlineData(true, "l2", """{"rows":[{"cells":[{"name":"bad"}]}]}""", "rows[0].cells[0].name is bad")]
    [InlineData(false, "l3", Deep, "grids[0].rows[0].cells[0].name is bad")]
    [InlineData(true, "l3", Deep, "grids[0].rows[0].cells[0].name is bad")]
    public async Task A_refused_element_is_evaluated_once(bool stj, string route, string body, string message)
    {
        var (status, text, calls) = await Once(stj, route, body);

        Assert.Equal(400, status);
        Assert.Equal("{\"error\":\"" + message + "\"}", text);
        Assert.Equal(1, calls);
    }

    [Theory(DisplayName = "[SEC][UC-025] [APIL-110 AC11] a check that remembers its input and a required member answer "
                          + "with the path of the element, not with a second evaluation's text")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_stateful_check_keeps_the_first_evaluations_answer(bool stj)
    {
        var (status, text, _) = await Once(stj, "rows", """{"items":[{"code":"c1"}]}""");

        Assert.Equal((400, """{"error":"items[0].qty is needed"}"""), (status, text));
    }

    [Theory(DisplayName = "[SEC][UC-025] [APIL-110 AC11] a check that refuses only on its first call keeps the path")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_check_that_refuses_once_keeps_the_path(bool stj)
    {
        var (status, text, _) = await Once(stj, "flk", """{"items":[{"tag":"t"}]}""");

        Assert.Equal((400, """{"error":"items[0].tag is flaky"}"""), (status, text));
    }
}
