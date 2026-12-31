using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class WireShapeWriteOrderTests
{
    private const string Types = """
        public class Root
        {
            public string Inherited { get; set; } = "";
            public virtual string Renamed { get; set; } = "";
            [System.Text.Json.Serialization.JsonIgnore] public virtual string Revived { get; set; } = "";
            public virtual string Retired { get; set; } = "";
            public string Shadowed { get; set; } = "";
            public string Covered { get; set; } = "";
            public string Kept { get; set; } = "";
        }

        public sealed class Leaf : Root
        {
            public string First { get; set; } = "";
            public override string Renamed { get; set; } = "";
            [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
            public override string Revived { get; set; } = "";
            [System.Text.Json.Serialization.JsonIgnore] public override string Retired { get; set; } = "";
            public new int Shadowed { get; set; }
            public new int Covered;
            private new string Kept = "";
            [System.Text.Json.Serialization.JsonIgnore] public string Old { get; set; } = "";
            [JsonPropertyName("old")] public string Successor { get; set; } = "";
            [System.Text.Json.Serialization.JsonIgnore, JsonPropertyName("old")]
            public string Older { get; set; } = "";
            public string Constant { get; } = "";
            internal string Unseen { get; set; } = "";
            public string Read() => Kept;
        }

        public class Held<T> { public virtual T? Item { get; set; } }
        public sealed class Holder : Held<int> { public override int Item { get; set; } public int After { get; set; } }
        public record Pair(string First, string Second);
        public sealed record Longer(string First, string Second, string Third) : Pair(First, Second)
        {
            public int Later { get; set; }
        }
        public struct Point { public int X { get; set; } public int Y { get; set; } }
        public class Top { public string Far { get; set; } = ""; public string Masked { get; set; } = ""; }
        public class Middle : Top { public new int Masked; }
        public sealed class Bottom : Middle { public int Near { get; set; } }
        """;

    private const string Actions = """
        [Get("leaf")]
        public Task<Outcome<Leaf>> Get() => null!;

        [Get("holder")]
        public Task<Outcome<Holder>> Hold() => null!;

        [Get("longer")]
        public Task<Outcome<Longer>> Extend() => null!;

        [Get("point")]
        public Task<Outcome<Point>> Spot() => null!;

        [Get("bottom")]
        public Task<Outcome<Bottom>> Dig() => null!;
        """;

    private static readonly CSharpCompilation Compilation = WireShapeFixture.Compile(Types, Actions);

    [Theory(DisplayName = "[APIL-222] AC2 a result lists its members in the order the emitted codec writes them: "
        + "overrides, hidden members, ignore attributes and a taken name included")]
    [InlineData("Get", "Leaf", "first shadowed old constant inherited renamed revived kept")]
    [InlineData("Hold", "Holder", "after item")]
    [InlineData("Extend", "Longer", "third later first second")]
    [InlineData("Spot", "Point", "x y")]
    [InlineData("Dig", "Bottom", "near far")]
    public void The_order_is_the_codecs(string action, string type, string names)
    {
        var shape = WireShapeFixture.Read(Compilation, action);
        var codec = GeneratorCompileHarness.Run(Compilation, new JsonCodecGenerator())
            .Text("ApiLite.JsonCodecs.g.cs");
        var written = Regex.Matches(
                JsonLiteCodec.WriterBody(codec, "global::Shapes." + type),
                @"WritePropertyName\(\s*""(?<name>[^""]*)""")
            .Select(match => match.Groups["name"].Value);

        var listed = Assert.Single(shape.Results).Members.Select(member => member.Name).ToArray();

        Assert.Equal(names.Split(' '), listed);
        Assert.Equal(written, listed);
        Assert.Empty(shape.Reasons);
    }
}
