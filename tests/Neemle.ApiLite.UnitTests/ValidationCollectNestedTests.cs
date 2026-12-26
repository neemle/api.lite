using System.Collections;
using System.Reflection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-153 (APIL-72 L26b): Collect walks [Valid] objects and collections as Validate does, names each error by its wire
// path, leaves a member alone once it added an error of its own, and stops at the sink's cap.
[Trait("Layer", "Unit")]
public sealed class ValidationCollectNestedTests
{
    private const string Source = """
        using System;
        using System.Collections;
        using System.Collections.Generic;
        using System.Text.Json.Serialization;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;
        namespace Nest;

        public sealed class Item
        {
            [Required(ErrorMessage = "{Field} is required"), JsonPropertyName("item_code")]
            public string? Code { get; set; } = "ab";

            [Minimum(1)] public int Amount { get; set; } = 1;
        }

        public sealed class Owner
        {
            [Valid] public Item? Main { get; set; }
        }

        public sealed class Order
        {
            [Valid, JsonPropertyName("the_owner")] public Owner? Owner { get; set; }
            [MaxItems(3), Valid] public List<Item>? Lines { get; set; }
            [Valid] public Item?[]? Spare { get; set; }
            [Valid] public IReadOnlyCollection<Item>? Counted { get; set; }
            [Valid, Check(nameof(Known))] public IReadOnlyList<Item>? Extra { get; set; }

            public static bool Known(IReadOnlyList<Item>? value) => value is null || value.Count != 2;
        }

        public sealed class Patch
        {
            [MinLength(2)] public Optional<string> Title { get; set; }
            [Minimum(1)] public Clearable<int> Size { get; set; }
            [Valid] public Optional<Item> Line { get; set; }
        }

        public sealed class Endless : IReadOnlyList<Item>
        {
            private readonly Item _refused = new() { Amount = 0 };

            public int Reads { get; private set; }

            public int Count => 1_000_000;

            public Item this[int index]
            {
                get
                {
                    Reads++;
                    return _refused;
                }
            }

            public IEnumerator<Item> GetEnumerator() => throw new NotSupportedException();

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }

        public sealed class Flood
        {
            [Valid] public IReadOnlyList<Item>? Lines { get; set; }
        }

        public sealed class Short
        {
            [MinLength(1), MaxLength(5)] public string? Text { get; set; } = "ok";
        }

        public sealed class Wide
        {
            [Valid] public List<Short>? All { get; set; }
        }

        public sealed class Endlessly : IReadOnlyCollection<Item>
        {
            private readonly Item _refused = new() { Amount = 0 };

            public int Reads { get; private set; }

            public int Count => 1_000_000;

            public IEnumerator<Item> GetEnumerator()
            {
                for (var i = 0; i < Count; i++)
                {
                    Reads++;
                    yield return _refused;
                }
            }

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }

        public sealed class Sack
        {
            [Valid] public IReadOnlyCollection<Item>? Lines { get; set; }
        }

        public sealed class Shelf
        {
            [Valid] public IReadOnlyList<Item>? Lines { get; set; }
        }

        public sealed class Store
        {
            [Valid] public List<Shelf>? Shelves { get; set; }
        }

        public sealed class Rack(params Shelf[] shelves) : IReadOnlyList<Shelf>
        {
            public int Reads { get; private set; }

            public int Count => shelves.Length;

            public Shelf this[int index]
            {
                get
                {
                    Reads++;
                    return shelves[index];
                }
            }

            public IEnumerator<Shelf> GetEnumerator() => throw new NotSupportedException();

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }

        public sealed class Depot
        {
            [Valid] public IReadOnlyList<Shelf>? Shelves { get; set; }
        }

        public sealed class Mixed
        {
            [Required] public string? First { get; set; }
            [Valid] public Item? Main { get; set; }
            [Minimum(1)] public int Middle { get; set; }
            [Valid] public List<Item>? Lines { get; set; }
            [MinLength(2)] public string? Last { get; set; }
        }

        public static class Make
        {
            private static Item Bad() => new() { Amount = 0 };

            public static object TwoLevels() => new Order { Owner = new Owner { Main = new Item { Code = null } } };

            public static object NullOwner() => new Order();

            public static object Indexed() => new Order { Lines = new() { new Item(), Bad() } };

            public static object NullElement() => new Order { Lines = new() { new Item(), null!, Bad() } };

            public static object NullableElement() => new Order { Spare = new Item?[] { null, Bad() } };

            public static object Counting() => new Order { Counted = new List<Item> { new(), new(), Bad() } };

            public static object Oversized() => new Order { Lines = new() { Bad(), Bad(), Bad(), Bad() } };

            public static object CheckSkipped() => new Order { Extra = new List<Item> { new(), Bad() } };

            public static object CheckRuns() => new Order { Extra = new List<Item> { new(), new() } };

            public static object Sent() => new Patch
            {
                Title = Optional<string>.Of("a"), Size = Clearable<int>.Of(0), Line = Optional<Item>.Of(Bad()),
            };

            public static object Absent() => new Patch();

            public static object Everything() => new Mixed
            {
                Main = new Item { Code = null, Amount = 0 },
                Lines = new() { Bad(), new Item { Code = null } },
                Last = "a",
            };

            public static object Enumerated(Endlessly lines) => new Sack { Lines = lines };

            public static object Stacked(Endless first, Endless second) =>
                new Store { Shelves = new() { new Shelf { Lines = first }, new Shelf { Lines = second } } };

            public static object Racked(Endless first, Endless second) =>
                new Depot { Shelves = new Rack(new Shelf { Lines = first }, new Shelf { Lines = second }) };

            public static object SentNull() => new Patch
            {
                Title = Optional<string>.Of(null), Size = Clearable<int>.Cleared, Line = Optional<Item>.Of(null),
            };

            public static object Valid(int count)
            {
                var all = new List<Short>(count);
                var one = new Short();
                for (var i = 0; i < count; i++) all.Add(one);
                return new Wide { All = all };
            }
        }
        """;

    private static readonly Lazy<Assembly> Built = new(() => GeneratorCompileHarness.EmitAndLoad(
        GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("Nest", Source, GeneratorCompileHarness.PlatformReferences()),
            new BuildProperties(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.ApiLiteValidationErrors"] = "list",
            }),
            new ValidationGenerator())));

    private static object Make(string method, params object[] arguments) =>
        Built.Value.GetType("Nest.Make")!.GetMethod(method)!.Invoke(null, arguments)!;

    private static MethodInfo? Method(string name, params Type[] parameters) =>
        Built.Value.GetType("Neemle.ApiLite.Validation.GeneratedValidation")!.GetMethod(
            name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, parameters);

    private static ValidationErrorSink Collect(object body, string method = "Collect")
    {
        var sink = new ValidationErrorSink();
        Method(method, body.GetType(), typeof(ValidationErrorSink))!.Invoke(null, [body, sink]);
        return sink;
    }

    private static string? Validate(object body, string method = "Validate") =>
        (string?)(Method(method, body.GetType()) ?? Method("Validate", body.GetType()))!.Invoke(null, [body]);

    private static string[] Errors(ValidationErrorSink sink) =>
        [.. sink.Errors.Select(e => e.Field + "|" + e.Code + "|" + e.Message)];

    public static TheoryData<string, string[]> Rows() => new()
    {
        { "TwoLevels", ["owner.main.code|required|owner.main.code is required"] },
        { "NullOwner", [] },
        { "Indexed", ["lines[1].amount|minimum|Amount must be at least 1"] },
        {
            "NullElement",
            ["lines[1]|required|lines[1] must not be null", "lines[2].amount|minimum|Amount must be at least 1"]
        },
        { "NullableElement", ["spare[1].amount|minimum|Amount must be at least 1"] },
        { "Counting", ["counted[2].amount|minimum|Amount must be at least 1"] },
        { "Oversized", ["lines|maxItems|Lines must have at most 3 items"] },
        { "CheckSkipped", ["extra[1].amount|minimum|Amount must be at least 1"] },
        { "CheckRuns", ["extra|check|Extra is not valid"] },
        {
            "Sent",
            [
                "title|minLength|Title must be at least 2 characters", "size|minimum|Size must be at least 1",
                "line.amount|minimum|Amount must be at least 1",
            ]
        },
        {
            "Everything",
            [
                "first|required|First is required", "main.code|required|main.code is required",
                "main.amount|minimum|Amount must be at least 1", "middle|minimum|Middle must be at least 1",
                "lines[0].amount|minimum|Amount must be at least 1", "lines[1].code|required|lines[1].code is required",
                "last|minLength|Last must be at least 2 characters",
            ]
        },
        { "Absent", [] },
        { "SentNull", [] },
    };

    [Theory(DisplayName = "[SEC][UC-027] each error is collected under its wire path, and the first text is what "
                          + "Validate returns")]
    [MemberData(nameof(Rows))]
    public void Nested_errors_are_collected(string body, string[] expected)
    {
        var sent = Make(body);

        Assert.Equal(expected, Errors(Collect(sent)));
        Assert.Equal(Validate(sent), Collect(sent).Errors.FirstOrDefault()?.Message);
    }

    [Fact(DisplayName = "[UC-027] CollectRest walks with the REST names, in the path and in {Field}")]
    public void The_REST_path_is_used()
    {
        var sent = Make("TwoLevels");

        Assert.Equal(
            new[] { "the_owner.main.item_code|required|the_owner.main.item_code is required" },
            Errors(Collect(sent, "CollectRest")));
        Assert.Equal(Validate(sent, "ValidateRest"), Collect(sent, "CollectRest").Errors[0].Message);
    }

    [Fact(DisplayName = "[SEC][UC-027] a million refused elements are read a hundred and one times", Timeout = 10_000)]
    public async Task The_cap_bounds_the_reads()
    {
        var endless = Activator.CreateInstance(Built.Value.GetType("Nest.Endless")!)!;
        var flood = Activator.CreateInstance(Built.Value.GetType("Nest.Flood")!)!;
        flood.GetType().GetProperty("Lines")!.SetValue(flood, endless);

        var sink = await Task.Run(() => Collect(flood));

        Assert.Equal((ValidationErrorSink.Cap, true), (sink.Count, sink.Truncated));
        Assert.Equal(101, (int)endless.GetType().GetProperty("Reads")!.GetValue(endless)!);
    }

    private static object Created(string type) => Activator.CreateInstance(Built.Value.GetType("Nest." + type)!)!;

    private static int Reads(object collection) =>
        (int)collection.GetType().GetProperty("Reads")!.GetValue(collection)!;

    [Fact(DisplayName = "[SEC][UC-027] an enumerated collection is left at the cap too", Timeout = 10_000)]
    public async Task The_cap_ends_an_enumeration()
    {
        var lines = Created("Endlessly");
        var body = Make("Enumerated", lines);

        var sink = await Task.Run(() => Collect(body));

        Assert.Equal((ValidationErrorSink.Cap, true), (sink.Count, sink.Truncated));
        Assert.Equal(101, Reads(lines));
    }

    [Fact(DisplayName = "[SEC][UC-027] the cap reached two levels down ends the level above as well", Timeout = 10_000)]
    public async Task The_cap_ends_every_level()
    {
        var first = Created("Endless");
        var second = Created("Endless");
        var body = Make("Stacked", first, second);

        var sink = await Task.Run(() => Collect(body));

        Assert.Equal((ValidationErrorSink.Cap, true), (sink.Count, sink.Truncated));
        Assert.Equal("shelves[0].lines[0].amount", sink.Errors[0].Field);
        Assert.Equal((101, 0), (Reads(first), Reads(second)));
    }

    [Fact(DisplayName = "[SEC][UC-027] the level above reads no further element once the cap is reached below it",
        Timeout = 10_000)]
    public async Task The_cap_ends_the_outer_loop()
    {
        var body = Make("Racked", Created("Endless"), Created("Endless"));
        var shelves = body.GetType().GetProperty("Shelves")!.GetValue(body)!;

        var sink = await Task.Run(() => Collect(body));

        Assert.Equal((ValidationErrorSink.Cap, true), (sink.Count, sink.Truncated));
        Assert.Equal(1, Reads(shelves));
    }

    [Fact(DisplayName = "[SEC][UC-027] walking a hundred thousand valid elements builds no path text")]
    public void A_valid_walk_allocates_no_text()
    {
        var body = Make("Valid", 100_000);
        var collect = Method("Collect", body.GetType(), typeof(ValidationErrorSink))!;
        object[] arguments = [body, new ValidationErrorSink()];
        collect.Invoke(null, arguments);

        var before = GC.GetAllocatedBytesForCurrentThread();
        collect.Invoke(null, arguments);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.InRange(allocated, 0, 64 * 1024);
        Assert.Equal(0, ((ValidationErrorSink)arguments[1]).Count);
    }

    [Fact(DisplayName = "[SEC][UC-027] where a cycle leaves the walk into an element out, a null element is still "
                        + "collected and the element is not walked")]
    public void A_null_element_on_a_cycle_is_collected()
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("Looped", """
                using System.Collections.Generic;
                using Neemle.ApiLite.Validation;
                namespace Looped;

                public sealed class Tree
                {
                    [Required] public string? Id { get; set; } = "t";
                    [Valid] public List<Tree>? Children { get; set; }
                }
                """, GeneratorCompileHarness.PlatformReferences()),
            new BuildProperties(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.ApiLiteValidationErrors"] = "list",
            }),
            new ValidationGenerator());
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        var type = assembly.GetType("Looped.Tree")!;
        var child = Activator.CreateInstance(type)!;
        type.GetProperty("Id")!.SetValue(child, null);
        var children = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(type))!;
        children.Add(child);
        children.Add(null);
        var body = Activator.CreateInstance(type)!;
        type.GetProperty("Children")!.SetValue(body, children);
        var sink = new ValidationErrorSink();

        assembly.GetType("Neemle.ApiLite.Validation.GeneratedValidation")!.GetMethod(
                "Collect", BindingFlags.Static | BindingFlags.NonPublic, [type, typeof(ValidationErrorSink)])!
            .Invoke(null, [body, sink]);

        Assert.Single(run.Diagnostics, d => d.Id == "APILITE045");
        Assert.Equal(new[] { "children[1]|required|children[1] must not be null" }, Errors(sink));
    }

    [Fact(DisplayName = "[UC-027] the sink writes the path of where the walk stands")]
    public void The_sink_writes_the_path()
    {
        var sink = new ValidationErrorSink();
        Assert.Equal("name", sink.Path("name"));

        sink.Enter("owner");
        sink.Enter("lines", 2);
        Assert.Equal("owner.lines[2].name", sink.Path("name"));

        sink.Leave();
        Assert.Equal("owner.name", sink.Path("name"));
        sink.Leave();
        Assert.Equal("name", sink.Path("name"));
    }
}
