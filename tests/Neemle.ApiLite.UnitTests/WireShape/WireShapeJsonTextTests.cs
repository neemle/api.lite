using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class WireShapeJsonTextTests
{
    private const string Types = """
        public sealed class MoneyConverter : JsonConverter<Money>
        {
            public override Money Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => null!;
            public override void Write(Utf8JsonWriter writer, Money value, JsonSerializerOptions options) { }
        }
        public sealed record Money(decimal Cents);
        public sealed class AmountConverter : JsonConverter<Amount>
        {
            public override Amount Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => null!;
            public override void Write(Utf8JsonWriter writer, Amount value, JsonSerializerOptions options) { }
        }
        [JsonConverter(typeof(AmountConverter))] public sealed record Amount(decimal Cents);

        public sealed record Free(
            object Any, JsonElement Element, JsonLiteValue Lite, ConfiguredFieldMap Fields, FieldObjectValue Bag,
            [property: JsonConverter(typeof(MoneyConverter))] Money Price, Amount Total, List<object?> Many,
            Optional<int> Maybe, Clearable<int> Rank, StrictNumeric<int> Quota, McpFragmentValue<int> Fragment);

        public sealed class Older
        {
            public string Label { get; set; } = "";
            [JsonInclude] public int Field;
            [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
            public Clearable<int> Rank { get; set; }
        }
        """;

    private const string Actions = """
        [Post("free")] public Task<IResult> Take(Free free) => null!;
        [Post("older")] public Task<Outcome<Older>> Old(Older older) => null!;
        """;

    [Fact(DisplayName = "[APIL-222] AC4 object, JsonElement, JsonLiteValue, the field types and host-converted members "
        + "are JSON text, and a wrapper is what it wraps")]
    public void Json_text_is_not_walked_into()
    {
        var shape = WireShapeFixture.Read(WireShapeFixture.Compile(Types, Actions), "Take");

        Assert.Equal(
            [
                "Free: any=json, element=json, lite=json, fields={json}, bag=json, price=json, total=json, "
                + "many=[json], maybe=int, rank=int, quota=int, fragment=int",
            ],
            WireShapeFixture.Spelt(shape.Requests));
        Assert.Empty(shape.Reasons);
    }

    [Fact(DisplayName = "[APIL-222] AC2 under ApiLiteJson=stj the fields and the extension data follow the "
        + "System.Text.Json rules, and the codec is not asked")]
    public void The_system_text_json_path_follows_its_rules()
    {
        var shape = WireShapeFixture.Read(
            WireShapeFixture.Compile(Types, Actions), "Old", ("ApiLiteJson", "stj"));

        Assert.Equal(["Older: label=string, field=int, rank=json"], WireShapeFixture.Spelt(shape.Requests));
        Assert.Equal(["Older: label=string, rank=json, field=int"], WireShapeFixture.Spelt(shape.Results));
        Assert.Empty(shape.Reasons);
    }
}
