using Neemle.ApiLite.Generator;
using Xunit;
using Primitive = Neemle.ApiLite.Generator.WireShape.Kind;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class WireShapeKindTests
{
    private const string Types = """
        public enum Tiny : byte { Low = 1, High = 200 }
        [Flags] public enum Mask : ulong { None = 0, A = 1, Top = 9223372036854775808UL }
        public enum Signed { Minus = -1, Zero = 0, One = 1, Uno = 1 }
        public sealed record Line(string Label);
        public sealed record Scalars(
            bool Yes, sbyte Small, short Short, int Middle, long Long, byte Octet, ushort UShort, uint UMiddle,
            ulong ULong, float Float, double Wide, decimal Money, char Letter, string Text, Uri Link, Guid Key,
            DateTime When, DateTimeOffset Zoned, DateOnly Day, TimeOnly Time, TimeSpan Span, byte[] Raw);
        public sealed record Others(
            Tiny Tiny, Mask Mask, Signed Signed, object Any, JsonElement Element, Line One, List<Line> Many,
            Dictionary<string, Line> ByKey, ConfiguredFieldMap Fields, FieldObjectValue Bag, Tiny? Again);
        """;

    private const string Actions = """
        [Post("scalars")] public Task<Outcome<Scalars>> Scalar(Scalars body) => null!;
        [Post("others")] public Task<Outcome<Others>> Other(Others body) => null!;
        """;

    private static readonly Primitive[] Rows =
    [
        Primitive.Bool, Primitive.SByte, Primitive.Int16, Primitive.Int32, Primitive.Int64, Primitive.Byte,
        Primitive.UInt16, Primitive.UInt32, Primitive.UInt64, Primitive.Single, Primitive.Double, Primitive.Decimal,
        Primitive.Char, Primitive.String, Primitive.Uri, Primitive.Guid, Primitive.DateTime, Primitive.DateTimeOffset,
        Primitive.DateOnly, Primitive.TimeOnly, Primitive.TimeSpan, Primitive.Bytes,
    ];

    [Fact(DisplayName = "[APIL-268] AC1 every scalar row of the type table has its own kind, on both sides")]
    public void Every_scalar_row_is_a_kind()
    {
        var shape = WireShapeFixture.Read(WireFactsFixture.Compile(Types, Actions), "Scalar");

        foreach (var messages in new[] { shape.Requests, shape.Results })
        {
            var members = WireFactsFixture.Single(messages, "Scalars").Members;
            Assert.All(members, member => Assert.Equal(WireShape.Form.Scalar, member.Value.Form));
            Assert.Equal(Rows, members.Select(member => member.Value.Kind));
        }
    }

    [Fact(DisplayName = "[APIL-268] AC1 a type that is no scalar row has no kind")]
    public void No_other_type_is_given_a_kind()
    {
        var compilation = WireFactsFixture.Compile(Types, Actions);

        var line = compilation.GetTypeByMetadataName("Shapes.Line")!;

        Assert.Equal(Primitive.None, WireShapeFacts.KindOf(line));
    }

    [Fact(DisplayName = "[APIL-268] AC1 an enum, a JSON value, an object by reference, a list and a map are told by "
        + "their form and have no scalar kind")]
    public void The_other_rows_are_forms()
    {
        var shape = WireShapeFixture.Read(WireFactsFixture.Compile(Types, Actions), "Other");

        var members = WireFactsFixture.Single(shape.Requests, "Others").Members;

        Assert.Equal(
            [
                "enum Tiny", "enum Mask", "enum Signed", "json", "json", "@Line", "[@Line]", "{@Line}", "{json}",
                "json", "enum Tiny",
            ],
            members.Select(member => WireShapeFixture.Spelt(member.Value)));
        Assert.All(members, member => Assert.Equal(Primitive.None, member.Value.Kind));
    }

    [Fact(DisplayName = "[APIL-268] AC4 each type carries its name, and each enum once its names and values, the flags "
        + "mark and the underlying width")]
    public void Types_and_enums_are_described()
    {
        var shape = WireShapeFixture.Read(WireFactsFixture.Compile(Types, Actions), "Other");

        Assert.Equal(["Others", "Line"], shape.Requests.Select(message => message.Name));
        Assert.Equal(["Others", "Line"], shape.Results.Select(message => message.Name));
        Assert.Equal(
            [
                "global::Shapes.Tiny|Tiny|False|Byte|Low=1,High=200",
                "global::Shapes.Mask|Mask|True|UInt64|None=0,A=1,Top=9223372036854775808",
                "global::Shapes.Signed|Signed|False|Int32|Minus=-1,Zero=0,One=1,Uno=1",
            ],
            shape.Enums.Select(e => $"{e.Id}|{e.Name}|{e.Flags}|{e.Underlying}|"
                + string.Join(",", e.Members.Select(m => $"{m.Name}={m.Value}"))));
    }
}
