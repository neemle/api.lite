using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class RequiredShapeTests
{
    private const string Source = """
        using System.Collections.Generic;
        using System.Text.Json;
        using System.Text.Json.Serialization;
        using Neemle.ApiLite;
        namespace R
        {
            public sealed record Line(string Sku, int Count = 1, string? Note = null);

            public sealed class Box
            {
                public List<Line?> Maybe { get; set; } = new();
                public Line[]? Lines { get; set; }
                public Dictionary<string, int> Prices { get; set; } = new();
                public Box? Next { get; set; }
            }

            public sealed class Odd
            {
                public Optional<int> Floor { get; set; }
                public Optional<string> Label { get; set; }
                public Optional<int?> Ceiling { get; set; }
                public Clearable<int> Cleared { get; set; }
                public object Any { get; set; } = null!;
                public JsonElement Raw { get; set; }
                public ConfiguredFieldMap Fields { get; set; }
        #nullable disable
                public string Old { get; set; }
        #nullable enable
                public required string? Needed { get; set; }
                [JsonRequired] public int? Marked { get; set; }
                [Neemle.JsonLite.JsonLiteRequired] public string? Lite { get; set; }
                [JsonConverter(typeof(Hand))] public Line Own { get; set; }
                [JsonIgnore] public int Skipped { get; set; }
            }

            public sealed class Hand : JsonConverter<Line>
            {
                public override Line Read(
                    ref Utf8JsonReader reader, System.Type type, JsonSerializerOptions options) => null!;
                public override void Write(Utf8JsonWriter writer, Line value, JsonSerializerOptions options) { }
            }

            public sealed class Defaults
            {
                public string Set { get; set; } = "a";
                public string Init { get; init; } = "b";
                public int Count { get; set; }
            }

            public sealed class Fielded
            {
                [JsonInclude] public int Amount = 5;
                [JsonInclude] public int Bare;
                [JsonInclude] public required string? Named;
            }

            public sealed class Grow<T>
            {
                public Grow<Grow<T>>? Next { get; set; }
                public int Size { get; set; }
            }

            public sealed class Split<T>
            {
                public Split<List<T>>? Left { get; set; }
                public Split<T[]>? Right { get; set; }
                public int Size { get; set; }
            }

            public sealed class Maybe
            {
                public Optional<List<string>> Items { get; set; }
            }

            public sealed class Named
            {
                [JsonPropertyName("ID")] public int Id { get; set; }
                public string Name { get; set; } = null!;
            }

            public sealed class Free
            {
                public string? Text { get; set; }
                public int? Count { get; set; }
            }

            public sealed class Holder
            {
                public Grow<int> Grown { get; set; } = null!;
                public Split<int> Parted { get; set; } = null!;
            }
        }
        """;

    private static string? Shape(string type, string mode = "jsonlite")
    {
        var compilation = GeneratorCompileHarness.Compile("Shapes", Source, GeneratorCompileHarness.ShippedReferences());
        var wire = OpenApiWireSettings.From(new BuildProperties(
            new Dictionary<string, string> { ["build_property.ApiLiteJson"] = mode }).GlobalOptions);
        var found = type is "Grown" or "Parted"
            ? OpenApiBodySchema.TypeOf(compilation.GetTypeByMetadataName("R.Holder")!.GetMembers(type).Single())
            : compilation.GetTypeByMetadataName("R." + type)!;
        return RequiredMembers.Shape(found, wire, compilation.Assembly);
    }

    [Fact(DisplayName = "[APIL-211 AC17] a parameter or property with no default is required, and null is refused "
                        + "where the type has none")]
    public void A_record_states_what_it_must_carry() =>
        Assert.Equal("""[{"sku":[3,-1],"count":[2,-1],"note":[0,-1]}]""", Shape("Line"));

    [Fact(DisplayName = "[APIL-211 AC17] lists, arrays, dictionaries and a recursive member are walked")]
    public void Containers_are_walked() => Assert.Equal(
        """[{"maybe":[2,1],"lines":[0,3],"prices":[2,4],"next":[0,0]},[0,2],"""
        + """{"sku":[3,-1],"count":[2,-1],"note":[0,-1]},[2,2],[2,-1]]""",
        Shape("Box"));

    [Fact(DisplayName = "[APIL-211 AC17] wrappers, any-JSON, oblivious and nullable members are not required, and a "
                        + "marked member is")]
    public void What_is_not_required_is_left_alone() => Assert.Equal(
        "[{\"floor\":[2,-1],\"label\":[0,-1],\"ceiling\":[0,-1],\"cleared\":[0,-1],\"any\":[0,-1],"
        + "\"raw\":[0,-1],\"fields\":[3,-1],\"old\":[0,-1],\"needed\":[1,-1],\"marked\":[1,-1],"
        + "\"lite\":[1,-1],\"own\":[0,-1]}]",
        Shape("Odd"));

    [Theory(DisplayName = "[APIL-211 AC17] an initializer is a default, except on an init member under the default "
                          + "JSON path, which loses it")]
    [InlineData("jsonlite", """[{"set":[2,-1],"init":[3,-1],"count":[3,-1]}]""")]
    [InlineData("stj", """[{"set":[2,-1],"init":[2,-1],"count":[3,-1]}]""")]
    public void An_initializer_is_a_default(string mode, string expected) =>
        Assert.Equal(expected, Shape("Defaults", mode));

    [Fact(DisplayName = "[APIL-211 AC17] under System.Text.Json an included field is a member")]
    public void An_included_field_is_a_member() => Assert.Equal(
        """[{"amount":[2,-1],"bare":[3,-1],"named":[1,-1]}]""", Shape("Fielded", "stj"));

    [Fact(DisplayName = "[APIL-211 AC17] a type that expands without end stops at the depth a body can have")]
    public void An_expanding_type_ends() => Assert.Equal(64, Shape("Grown")!.Split('{').Length - 1);

    [Fact(DisplayName = "[APIL-211 AC17] a type that expands on two sides stops at the number of types a body has")]
    public void A_branching_expanding_type_ends() =>
        Assert.Equal(OpenApiBodySchema.MaxTypes, Shape("Parted")!.Split('{').Length - 1);

    [Fact(DisplayName = "[APIL-211 AC17] a wrapper System.Text.Json has no reader for is not walked")]
    public void A_wrapper_without_a_reader_is_left_to_the_serializer()
    {
        Assert.Equal("""[{"items":[0,1]},[2,-1]]""", Shape("Maybe"));
        Assert.Null(Shape("Maybe", "stj"));
    }

    private static int Objects(string source, string type)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "Wide", "namespace W { " + source + " }", GeneratorCompileHarness.ShippedReferences());
        var wire = OpenApiWireSettings.From(BuildProperties.None.GlobalOptions);
        return RequiredMembers.Shape(compilation.GetTypeByMetadataName("W." + type)!, wire, compilation.Assembly)!
            .Split('{').Length - 1;
    }

    [Fact(DisplayName = "[SEC][APIL-211 AC17] a type met first far down a chain is walked where a shorter way reaches it")]
    public void A_short_way_to_a_deep_type_is_followed()
    {
        var chain = Enumerable.Range(0, 71).Select(i =>
            "public sealed class C" + i + " { public string Name { get; set; } = null!; "
            + (i < 70 ? "public C" + (i + 1) + "? Next { get; set; } " : "")
            + (i == 0 ? "public C40? Jump { get; set; } " : "") + "}");

        Assert.Equal(71, Objects(string.Join(" ", chain), "C0"));
    }

    [Fact(DisplayName = "[SEC][APIL-211 AC17] lists and dictionaries do not count against the number of types")]
    public void Containers_do_not_count_as_types()
    {
        var items = Enumerable.Range(1, 1001).ToList();
        var types = items.Select(i => "public sealed class T" + i + " { public string Name { get; set; } = null!; }");
        var members = items.Select(
            i => "public System.Collections.Generic.List<T" + i + ">? M" + i + " { get; set; }");

        Assert.Equal(1002, Objects(
            string.Join(" ", types) + " public sealed class Root { " + string.Join(" ", members) + " }", "Root"));
    }

    [Fact(DisplayName = "[APIL-211 AC17] under System.Text.Json a name a member states itself is marked")]
    public void A_stated_name_is_marked() =>
        Assert.Equal("""[{"ID":[3,-1,1],"Name":[3,-1]}]""", Shape("Named", "stj"));

    [Fact(DisplayName = "[APIL-211 AC17] a body that asks nothing has no shape")]
    public void Nothing_asked_is_no_shape() => Assert.Null(Shape("Free"));

    [Fact(DisplayName = "[APIL-211 AC17] a member of a referenced assembly's type is required only when marked, and "
                        + "its null is still refused")]
    public void A_referenced_member_is_not_judged_for_absence()
    {
        var library = GeneratorCompileHarness.Compile(
            "Library", "namespace L { public sealed class Far { public string Name { get; set; } = \"\"; } }",
            GeneratorCompileHarness.ShippedReferences());
        var image = new MemoryStream();
        Assert.True(library.Emit(image).Success);
        var reference = Microsoft.CodeAnalysis.MetadataReference.CreateFromImage(image.ToArray());
        var user = GeneratorCompileHarness.Compile(
            "User", "namespace U { public sealed class Near { } }",
            [.. GeneratorCompileHarness.ShippedReferences(), reference]);
        var wire = OpenApiWireSettings.From(BuildProperties.None.GlobalOptions);

        var shape = RequiredMembers.Shape(user.GetTypeByMetadataName("L.Far")!, wire, user.Assembly);

        Assert.Equal("""[{"name":[2,-1]}]""", shape);
    }
}
