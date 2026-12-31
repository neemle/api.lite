using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// QA APIL-222, AC2: a result's members against what the emitted codec writes, over shapes the item's own tests leave out.
public sealed class QaDifferentialTests
{
    private const string Types = """
        public sealed class DropAttribute : Attribute { }
        public sealed class CalledAttribute(string name) : Attribute { public string Name => name; }

        public class A0
        {
            public virtual string Mid { get; set; } = "";
            [WireIgnore] public virtual string Wired { get; set; } = "";
            [JsonPropertyName("root_name")] public virtual string Named { get; set; } = "";
            public string Plain { get; set; } = "";
        }
        public class A1 : A0
        {
            [System.Text.Json.Serialization.JsonIgnore] public override string Mid { get; set; } = "";
            [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public override string Wired { get; set; } = "";
            public string OneOnly { get; set; } = "";
        }
        public sealed class A2 : A1
        {
            public override string Mid { get; set; } = "";
            public override string Named { get; set; } = "";
            public string Two { get; set; } = "";
        }

        public sealed class Cases
        {
            public int URL { get; set; }
            public int ID { get; set; }
            public int IOStream { get; set; }
            public int X { get; set; }
            public int ABCDef { get; set; }
            public int _x { get; set; }
            public int Über { get; set; }
            public int XML2Json { get; set; }
        }

        public class H0
        {
            public string ByMethod { get; set; } = "";
            public string ByType { get; set; } = "";
            public string ByInternal { get; set; } = "";
            public string ByPrivate { get; set; } = "";
            public int Retyped { get; set; }
        }
        public class H1 : H0
        {
            public new void ByMethod() { }
            public new sealed class ByType { }
            internal new string ByInternal { get; set; } = "";
            private new string ByPrivate { get; set; } = "";
            public new string Retyped { get; set; } = "";
        }
        public sealed class H2 : H1 { public string Last { get; set; } = ""; }

        public class G0<T> { public virtual T? Item { get; set; } public List<T> Many { get; set; } = []; }
        public class G1<T> : G0<List<T>> { public T? Own { get; set; } }
        public sealed class G2 : G1<int> { public override List<int>? Item { get; set; } public int End { get; set; } }

        public record R0(string A, string B);
        public record R1(string C, string A, string B) : R0(A, B);
        public sealed record R2(string D, string C, string A, string B) : R1(C, A, B);

        public abstract class Ab { public abstract string Need { get; set; } public string Base { get; set; } = ""; }
        public sealed class Ob : Ab { public int First { get; set; } public override string Need { get; set; } = ""; }

        public class S0 { public virtual string P { get; set; } = ""; public string Q { get; set; } = ""; }
        public sealed class S1 : S0 { public override string P => ""; }

        public class T0
        {
            [System.Text.Json.Serialization.JsonIgnore] public string Gone { get; set; } = "";
            [JsonPropertyName("swap")] public string Late { get; set; } = "";
        }
        public sealed class T1 : T0
        {
            [JsonPropertyName("gone")] public string First { get; set; } = "";
            [System.Text.Json.Serialization.JsonIgnore] public string Swap { get; set; } = "";
            public string Mid { get; set; } = "";
        }

        public sealed record Self(Dictionary<string, Self>? Kids, Self[]? Arr, List<List<Self>>? Grid, string Name);

        public sealed class C0
        {
            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? N { get; set; }
            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int D { get; set; }
            [JsonLiteIgnore] public int L { get; set; }
            public string K { get; set; } = "";
        }

        public readonly record struct V(int A, int B) { public int Sum => A + B; }

        public sealed class P0
        {
            [Drop] public int Dropped { get; set; }
            [Called("other")] public int Was { get; set; }
            public int Kept { get; set; }
        }
        """;

    private static readonly string[] Returned =
        ["A2", "Cases", "H2", "G2", "R2", "Ob", "S1", "T1", "Self", "C0", "V", "P0"];

    [Theory]
    [InlineData("", "", "")]
    [InlineData("AsDeclared", "Shapes.DropAttribute", "Shapes.CalledAttribute")]
    public void The_members_of_a_result_are_the_codecs(string naming, string ignore, string name)
    {
        var actions = string.Concat(Returned.Select(
            type => $"[Get(\"{type}\")] public Task<Outcome<{type}>> Get{type}() => null!;\n"));
        var compilation = WireShapeFixture.Compile(Types, actions);
        (string Name, string Value)[] properties =
        [
            ("JsonLiteNaming", naming), ("JsonLiteIgnoreAttributes", ignore), ("JsonLiteNameAttributes", name),
        ];
        var outcome = GeneratorCompileHarness.Run(
            compilation,
            new BuildProperties(properties.ToDictionary(x => "build_property." + x.Name, x => x.Value)),
            new JsonCodecGenerator());
        var codec = outcome.Text("ApiLite.JsonCodecs.g.cs");
        var differences = new List<string>();

        Assert.DoesNotContain(outcome.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        foreach (var type in Returned)
        {
            var shape = WireShapeFixture.Read(compilation, "Get" + type, properties);
            var written = Regex.Matches(
                    JsonLiteCodec.WriterBody(codec, "global::Shapes." + type),
                    @"WritePropertyName\(\s*""(?<name>[^""]*)""")
                .Select(match => match.Groups["name"].Value).ToArray();
            var message = shape.Results.First(m => m.Id == "global::Shapes." + type);
            var listed = message.Members.Select(member => member.Name).ToArray();
            Console.WriteLine($"QA {naming} {type}: {string.Join(" ", listed)}");
            if (written.Length == 0 || !listed.SequenceEqual(written))
                differences.Add($"{type}: listed [{string.Join(" ", listed)}] written [{string.Join(" ", written)}]");
            differences.AddRange(shape.Reasons.Select(reason => $"{type}: reason {reason}"));
        }

        Assert.Empty(differences);
    }
}
