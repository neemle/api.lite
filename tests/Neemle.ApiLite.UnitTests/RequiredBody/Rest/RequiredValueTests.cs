using System.Text.Json;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class RequiredValueTests
{
    private const string Source = """
        using System.Collections.Generic;
        using System.Text.Json;
        using System.Text.Json.Serialization;
        using Neemle.ApiLite;
        namespace V
        {
            public sealed class Nulls
            {
                public Dictionary<string, JsonElement>? Props { get; set; }
                public List<Neemle.JsonLite.JsonLiteValue>? Values { get; set; }
                public List<Clearable<System.Guid>>? Ids { get; set; }
                public List<Optional<int>>? Counts { get; set; }
                [McpConfiguredMap] public Dictionary<string, string>? Fields { get; set; }
            }

            public class Entity
            {
                protected Entity() => Kind = "entity";
                public string Kind { get; set; }
            }

            public sealed class Set : Entity
            {
                public Set()
                {
                    this.Tag = "t";
                    Mark = null!;
                    Once = "o";
                    Holder.Shared = "s";
                    if (Tag.Length > 0) Gone = "g";
                }

                public string Name { get; set; } = null!;
                public string Nick { get; set; } = default!;
                public int Size { get; set; } = default;
                public int Code { get; set; } = default!;
                public string Cast { get; set; } = (string)null!;
                public string Grouped { get; set; } = ("x");
                public string Tag { get; set; }
                public string Mark { get; set; }
                public string Gone { get; set; }
                public string Once { get; init; }
                public string Typed { get; set; } = default(string)!;
            }

            public static class Holder
            {
                public static string Shared = "";
            }

            public class Twice
            {
                protected Twice() => Kind = "twice";
                protected Twice(int size) => Kind = "sized";
                public string Kind { get; set; }
            }

            public sealed class Either : Twice { }

            public sealed class Outside
            {
                public extern Outside();
                public string Kind { get; set; }
            }

            public sealed record Param(string A = null!, int B = default, string C = "c");

            [JsonConverter(typeof(MoneyHand))]
            public sealed record Money(decimal Amount);

            public sealed record Tax(decimal Rate);

            public sealed class MoneyHand : JsonConverter<Money>
            {
                public override Money Read(
                    ref Utf8JsonReader reader, System.Type type, JsonSerializerOptions options) => null!;
                public override void Write(Utf8JsonWriter writer, Money value, JsonSerializerOptions options) { }
            }

            public sealed class TaxHand : JsonConverter<Tax>
            {
                public override Tax Read(
                    ref Utf8JsonReader reader, System.Type type, JsonSerializerOptions options) => null!;
                public override void Write(Utf8JsonWriter writer, Tax value, JsonSerializerOptions options) { }
            }

            public sealed class Priced
            {
                public Money Price { get; set; }
                public Tax Due { get; set; }
            }

            public sealed class Maker : JsonConverterFactory
            {
                public override bool CanConvert(System.Type type) => false;
                public override JsonConverter CreateConverter(System.Type type, JsonSerializerOptions options) => null!;
            }

            public sealed class Boxed
            {
                public Optional<List<string>> Items { get; set; }
            }

            [JsonSourceGenerationOptions(
                PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
                Converters = new[] { typeof(TaxHand), typeof(Maker) })]
            public partial class Context : JsonSerializerContext { }
        }
        """;

    private static string Shape(string type, string mode)
    {
        var compilation = GeneratorCompileHarness.Compile("Values", Source, GeneratorCompileHarness.ShippedReferences());
        var wire = OpenApiWireSettings.From(new BuildProperties(
            new Dictionary<string, string> { ["build_property.ApiLiteJson"] = mode }).GlobalOptions).In(compilation);
        return RequiredMembers.Shape(compilation.GetTypeByMetadataName("V." + type)!, wire, compilation.Assembly)!;
    }

    private static string Flags(string shape, params string[] members)
    {
        using var document = JsonDocument.Parse(shape);
        return string.Join(
            ",", members.Select(member => member + ":" + document.RootElement[0].GetProperty(member)[0].GetInt32()));
    }

    [Fact(DisplayName = "[APIL-211 AC17] null stays a value for any-JSON and wrapper elements and for a configured map")]
    public void Null_elements_that_are_values_are_left_alone() => Assert.Equal(
        """[{"props":[0,1],"values":[0,2],"ids":[0,3],"counts":[0,4],"fields":[0,-1]},[0,-1],[0,-1],[0,-1],[2,-1]]""",
        Shape("Nulls", "jsonlite"));

    [Theory(DisplayName = "[APIL-211 AC17] a member is optional only when leaving it out keeps a value the type "
                          + "declares, on both JSON paths")]
    [InlineData("jsonlite")]
    [InlineData("stj")]
    public void Only_a_real_value_makes_a_member_optional(string mode) => Assert.Equal(
        "name:3,nick:3,size:2,code:3,cast:3,grouped:2,tag:2,mark:3,gone:3,once:3,typed:3,kind:2",
        Flags(Shape("Set", mode), "name", "nick", "size", "code", "cast", "grouped", "tag", "mark", "gone", "once",
            "typed", "kind"));

    [Fact(DisplayName = "[APIL-211 AC17] what one of several base constructors assigns is not taken as a value")]
    public void An_unknown_base_constructor_gives_no_value() =>
        Assert.Equal("kind:3", Flags(Shape("Either", "jsonlite"), "kind"));

    [Fact(DisplayName = "[APIL-211 AC17] a constructor with no body assigns nothing")]
    public void A_bodyless_constructor_gives_no_value() =>
        Assert.Equal("kind:3", Flags(Shape("Outside", "jsonlite"), "kind"));

    [Fact(DisplayName = "[APIL-211 AC17] a wrapper a factory of the context reads is walked under System.Text.Json")]
    public void A_wrapper_with_a_factory_is_walked() =>
        Assert.Equal("""[{"items":[0,1]},[2,-1]]""", Shape("Boxed", "stj"));

    [Fact(DisplayName = "[APIL-211 AC17] a parameter default of null is no value")]
    public void A_null_parameter_default_is_no_value() =>
        Assert.Equal("a:3,b:2,c:2", Flags(Shape("Param", "jsonlite"), "a", "b", "c"));

    [Theory(DisplayName = "[APIL-211 AC17] under System.Text.Json a type read by its own converter is not walked")]
    [InlineData("stj", """[{"price":[3,-1],"due":[3,-1]}]""")]
    [InlineData("jsonlite", """[{"price":[3,1],"due":[3,2]},{"amount":[3,-1]},{"rate":[3,-1]}]""")]
    public void A_converted_type_is_not_walked(string mode, string expected) =>
        Assert.Equal(expected, Shape("Priced", mode));
}
