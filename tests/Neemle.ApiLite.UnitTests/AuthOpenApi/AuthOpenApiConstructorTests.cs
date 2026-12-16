using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Tests.OpenApiValidity;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthOpenApiConstructorTests
{
    private const string Types = """
        namespace K
        {
            public class Convenience
            {
                public Convenience() { }
                public Convenience(int g1) { G1 = g1; }
                public int G1 { get; }
                public int G2 { get; set; }
            }
            public class Marked
            {
                [Obsolete("kept for callers")] public Marked(int f1) { F1 = f1; }
                [JsonConstructor] public Marked(int f2, int f3) { F2 = f2; F3 = f3; }
                public int F1 { get; }
                public int F2 { get; }
                public int F3 { get; }
            }
            public class Reachable
            {
                public Reachable() { }
                [JsonConstructor] internal Reachable(int b1) { B1 = b1; }
                public int B1 { get; }
                public int B2 { get; set; }
            }
            public record Positional(int H1, int H2) { public int H3 { get; set; } }
            public class Mixed
            {
                public Mixed(int p1) { P1 = p1; }
                internal Mixed(int p1, int p2) { P1 = p1; P2 = p2; }
                public int P1 { get; }
                public int P2 { get; set; }
            }
            public class Sheltered
            {
                public Sheltered() { }
                [JsonConstructor] protected internal Sheltered(int j1) { J1 = j1; }
                public int J1 { get; }
                public int J2 { get; set; }
            }
            [ApiController("")]
            public class C
            {
                [Post("convenience")] public Task<IResult> A(Convenience body) =>
                    Task.FromResult(Results.Text("G1=" + body.G1 + "|G2=" + body.G2));
                [Post("marked")] public Task<IResult> B(Marked body) =>
                    Task.FromResult(Results.Text("F1=" + body.F1 + "|F2=" + body.F2 + "|F3=" + body.F3));
                [Post("reachable")] public Task<IResult> D(Reachable body) =>
                    Task.FromResult(Results.Text("B1=" + body.B1 + "|B2=" + body.B2));
                [Post("positional")] public Task<IResult> H(Positional body) =>
                    Task.FromResult(Results.Text("H1=" + body.H1 + "|H2=" + body.H2 + "|H3=" + body.H3));
                [Post("mixed")] public Task<IResult> M(Mixed body) =>
                    Task.FromResult(Results.Text("P1=" + body.P1 + "|P2=" + body.P2));
                [Post("sheltered")] public Task<IResult> S(Sheltered body) =>
                    Task.FromResult(Results.Text("J1=" + body.J1 + "|J2=" + body.J2));
            }
        }
        """;

    private const string Unusable = """
        namespace U
        {
            public class Hidden
            {
                public Hidden() { }
                [JsonConstructor] private Hidden(int c1) { C1 = c1; }
                public int C1 { get; }
                public int C2 { get; set; }
            }
            public class Rival
            {
                [JsonConstructor] public Rival(int d1) { D1 = d1; }
                [JsonConstructor] public Rival(int d2, int d3) { D2 = d2; D3 = d3; }
                public int D1 { get; }
                public int D2 { get; }
                public int D3 { get; }
                public int D4 { get; set; }
            }
            public class Twice
            {
                public Twice(string k1) { K1 = k1; }
                [JsonConstructor] internal Twice(int k2) { K2 = k2; }
                [JsonConstructor] internal Twice(int k3, int k4) { K3 = k3; K4 = k4; }
                public string K1 { get; } = "";
                public int K2 { get; }
                public int K3 { get; }
                public int K4 { get; }
                public int K5 { get; set; }
            }
            public class Several
            {
                public Several(int e1) { E1 = e1; }
                public Several(int e1, int e2) { E1 = e1; E2 = e2; }
                public int E1 { get; }
                public int E2 { get; }
                public int E3 { get; set; }
            }
            public class LiteMarked
            {
                public LiteMarked(int f1) { F1 = f1; }
                [Neemle.JsonLite.JsonLiteConstructor] public LiteMarked(int f2, int f3) { F2 = f2; F3 = f3; }
                public int F1 { get; }
                public int F2 { get; }
                public int F3 { get; }
                public int F4 { get; set; }
            }
            public class Selfish
            {
                public Selfish(Selfish other) { Other = other; }
                public Selfish Other { get; }
                public int S2 { get; set; }
            }
            [ApiController("")]
            public class C
            {
                [Post("selfish")] public Task<IResult> H(Selfish body) => Task.FromResult(Results.Ok());
                [Post("litemarked")] public Task<IResult> F(LiteMarked body) => Task.FromResult(Results.Ok());
                [Post("hidden")] public Task<IResult> A(Hidden body) => Task.FromResult(Results.Ok());
                [Post("rival")] public Task<IResult> B(Rival body) => Task.FromResult(Results.Ok());
                [Post("twice")] public Task<IResult> G(Twice body) => Task.FromResult(Results.Ok());
                [Post("several")] public Task<IResult> D(Several body) => Task.FromResult(Results.Ok());
                [Post("foreign")] public Task<IResult> E(Shop.Reached body) => Task.FromResult(Results.Ok());
            }
        }
        """;

    private const string Referenced = """
        namespace Shop
        {
            public class Reached
            {
                public Reached() { }
                [JsonConstructor] internal Reached(int z1) { Z1 = z1; }
                public int Z1 { get; }
                public int Z2 { get; set; }
            }
        }
        """;

    private const string LiteOnly = """
        namespace L
        {
            public class Lite
            {
                public Lite(int f1) { F1 = f1; }
                [Neemle.JsonLite.JsonLiteConstructor] public Lite(int f2, int f3) { F2 = f2; F3 = f3; }
                public int F1 { get; }
                public int F2 { get; }
                public int F3 { get; }
            }
            public record Copying
            {
                public Copying(int m1) { M1 = m1; }
                public Copying(Copying other) { M1 = other.M1; }
                public int M1 { get; }
                public int M2 { get; set; }
            }
            [ApiController("")]
            public class C
            {
                [Post("lite")] public Task<IResult> A(Lite body) =>
                    Task.FromResult(Results.Text("F1=" + body.F1 + "|F2=" + body.F2 + "|F3=" + body.F3));
                [Post("copying")] public Task<IResult> B(Copying body) =>
                    Task.FromResult(Results.Text("M1=" + body.M1 + "|M2=" + body.M2));
            }
        }
        """;

    private const string Context = """
        namespace K
        {
            [JsonSerializable(typeof(Convenience))] [JsonSerializable(typeof(Marked))]
            [JsonSerializable(typeof(Reachable))] [JsonSerializable(typeof(Positional))]
            [JsonSerializable(typeof(Mixed))] [JsonSerializable(typeof(Sheltered))]
            public partial class Wire : JsonSerializerContext { }
        }
        """;

    private const string UnusableContext = """
        namespace U
        {
            [JsonSerializable(typeof(Hidden))] [JsonSerializable(typeof(Rival))] [JsonSerializable(typeof(Several))]
            [JsonSerializable(typeof(Twice))] [JsonSerializable(typeof(Selfish))]
            [JsonSerializable(typeof(Shop.Reached))] [JsonSerializable(typeof(LiteMarked))]
            public partial class Wire : JsonSerializerContext { }
        }
        """;

    private static readonly Lazy<Assembly> JsonLite = new(() => AuthOpenApiRuntime.Build(Types));
    private static readonly Lazy<Assembly> SystemTextJson = new(() => AuthOpenApiRuntime.Build(Types + Context, true));
    private static readonly Lazy<string> UnusableJsonLite = new(() => Unused(false));
    private static readonly Lazy<string> UnusableStj = new(() => Unused(true));

    private static string Unused(bool stj) => AuthOpenApiRuntime.Generate(
        Unusable + (stj ? UnusableContext : ""), stj, references: AuthOpenApiRuntime.Library(Referenced))
        .Text("ApiLite.OpenApi.g.cs");

    private static string[] Described(string generated, string schema)
    {
        var literal = Regex.Match(generated, "Schemas = \"(?<text>.*)\";", RegexOptions.Multiline).Groups["text"];
        using var parsed = JsonDocument.Parse("{" + Regex.Unescape(literal.Value) + "}");
        return [.. parsed.RootElement.GetProperty(schema).GetProperty("properties").EnumerateObject()
            .Select(p => p.Name).Order()];
    }

    private static Assembly Of(bool stj) => stj ? SystemTextJson.Value : JsonLite.Value;

    private static string Cased(bool stj, string member) =>
        stj ? member : char.ToLowerInvariant(member[0]) + member[1..];

    private static string[] Documented(Assembly assembly, string schema)
    {
        var document = SecOpenApi.Document(assembly);
        Assert.Empty(OpenApiValidator.Validate(document).Findings);
        using var parsed = JsonDocument.Parse(document);
        return [.. parsed.RootElement.GetProperty("components").GetProperty("schemas").GetProperty(schema)
            .GetProperty("properties").EnumerateObject().Select(p => p.Name).Order()];
    }

    private static string Posted(bool stj, params string[] members) =>
        "{" + string.Join(",", members.Select(m => "\"" + Cased(stj, m) + "\":7")) + "}";

    [Theory(DisplayName = "[UC-030] [APIL-131 F12] a get-only property is a request member only when the one "
                          + "constructor the codec calls binds it: a parameterless constructor wins over a "
                          + "convenience one")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_convenience_constructor_binds_nothing(bool stj)
    {
        var answer = await AuthOpenApiRuntime.Call(
            Of(stj), "convenience", "POST", Posted(stj, "G1", "G2"));

        Assert.Equal((200, "G1=0|G2=7"), answer);
        Assert.Equal([Cased(stj, "G2")], Documented(Of(stj), "Convenience"));
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 F12] the marked constructor is the one that binds, whatever the others "
                          + "take")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_marked_constructor_binds(bool stj)
    {
        var answer = await AuthOpenApiRuntime.Call(
            Of(stj), "marked", "POST", Posted(stj, "F1", "F2", "F3"));

        Assert.Equal((200, "F1=0|F2=7|F3=7"), answer);
        Assert.Equal([Cased(stj, "F2"), Cased(stj, "F3")], Documented(Of(stj), "Marked"));
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 F13] an internal marked constructor binds, as the codecs read it")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_internal_marked_constructor_binds(bool stj)
    {
        var answer = await AuthOpenApiRuntime.Call(
            Of(stj), "reachable", "POST", Posted(stj, "B1", "B2"));

        Assert.Equal((200, "B1=7|B2=7"), answer);
        Assert.Equal([Cased(stj, "B1"), Cased(stj, "B2")], Documented(Of(stj), "Reachable"));
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 F13] a private marked constructor, an internal one of a referenced "
                          + "assembly, two marked constructors and several public ones with no parameterless one "
                          + "bind nothing")]
    [InlineData(false, "Hidden", "C2")]
    [InlineData(true, "Hidden", "C2")]
    [InlineData(false, "Rival", "D4")]
    [InlineData(true, "Rival", "D4")]
    [InlineData(false, "Twice", "K5")]
    [InlineData(true, "Twice", "K5")]
    [InlineData(false, "Several", "E3")]
    [InlineData(true, "Several", "E3")]
    [InlineData(false, "Reached", "Z2")]
    [InlineData(true, "Reached", "Z2")]
    [InlineData(true, "LiteMarked", "F4")]
    public void A_constructor_the_codec_cannot_use_binds_nothing(bool stj, string schema, string settable)
    {
        var generated = stj ? UnusableStj.Value : UnusableJsonLite.Value;

        Assert.Equal([Cased(stj, settable)], Described(generated, schema));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 F12] json.lite reads [JsonLiteConstructor] where stj does not: the "
                        + "document of the same type differs by codec")]
    public void The_json_lite_marker_is_not_read_by_stj()
    {
        Assert.Equal(["f2", "f3", "f4"], Described(UnusableJsonLite.Value, "LiteMarked"));
        Assert.Equal(["F4"], Described(UnusableStj.Value, "LiteMarked"));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 F13] an internal marked constructor of a library that does not grant the "
                        + "host access binds nothing, even where the compiler imports internal members")]
    public void An_internal_constructor_the_host_cannot_call_binds_nothing()
    {
        const string Host = "namespace H { [ApiController(\"\")] public class C { [Post(\"f\")] "
            + "public Task<IResult> A(Shop.Reached body) => Task.FromResult(Results.Ok()); } }";
        var compilation = GeneratorCompileHarness.Compile(
            "StrangerHost", AuthOpenApiRuntime.Usings + Host,
            [.. GeneratorCompileHarness.PlatformReferences(), AuthOpenApiRuntime.Library(Referenced)], nullable: false,
            uniqueName: false);
        var importing = compilation.WithOptions(
            compilation.Options.WithMetadataImportOptions(MetadataImportOptions.All));

        var run = GeneratorCompileHarness.Run(importing, new Generator.OpenApiGenerator());

        Assert.Contains(
            importing.GetTypeByMetadataName("Shop.Reached")!.InstanceConstructors, c => c.Parameters.Length == 1);
        Assert.Equal(["z2"], Described(run.Text("ApiLite.OpenApi.g.cs"), "Reached"));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 F13] an internal marked constructor of a library that grants the host "
                        + "access binds, as the codec can call it")]
    public void An_internal_constructor_of_a_friend_library_binds()
    {
        const string Friend = "[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"IvtHost\")] "
            + "namespace Shop { public class Friendly { public Friendly() { } "
            + "[JsonConstructor] internal Friendly(int y1) { Y1 = y1; } public int Y1 { get; } "
            + "public int Y2 { get; set; } } }";
        const string Host = "namespace H { [ApiController(\"\")] public class C { [Post(\"f\")] "
            + "public Task<IResult> A(Shop.Friendly body) => Task.FromResult(Results.Ok()); } }";
        var compilation = GeneratorCompileHarness.Compile(
            "IvtHost", AuthOpenApiRuntime.Usings + Host,
            [.. GeneratorCompileHarness.PlatformReferences(), AuthOpenApiRuntime.Library(Friend)], nullable: false,
            uniqueName: false);

        var run = GeneratorCompileHarness.Run(compilation, new Generator.OpenApiGenerator());

        Assert.Equal(["y1", "y2"], Described(run.Text("ApiLite.OpenApi.g.cs"), "Friendly"));
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 F12] the primary constructor of a record binds its members")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_record_primary_constructor_binds(bool stj)
    {
        var answer = await AuthOpenApiRuntime.Call(
            Of(stj), "positional", "POST", Posted(stj, "H1", "H2", "H3"));

        Assert.Equal((200, "H1=7|H2=7|H3=7"), answer);
        Assert.Equal(
            [Cased(stj, "H1"), Cased(stj, "H2"), Cased(stj, "H3")], Documented(Of(stj), "Positional"));
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 F12] an internal constructor next to the one public constructor is not "
                          + "a rival of it: the public one binds")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_internal_constructor_does_not_rival_the_public_one(bool stj)
    {
        var answer = await AuthOpenApiRuntime.Call(Of(stj), "mixed", "POST", Posted(stj, "P1", "P2"));

        Assert.Equal((200, "P1=7|P2=7"), answer);
        Assert.Equal([Cased(stj, "P1"), Cased(stj, "P2")], Documented(Of(stj), "Mixed"));
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 F13] a protected internal marked constructor binds, as the codecs read "
                          + "it from the same assembly")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_protected_internal_marked_constructor_binds(bool stj)
    {
        var answer = await AuthOpenApiRuntime.Call(Of(stj), "sheltered", "POST", Posted(stj, "J1", "J2"));

        Assert.Equal((200, "J1=7|J2=7"), answer);
        Assert.Equal([Cased(stj, "J1"), Cased(stj, "J2")], Documented(Of(stj), "Sheltered"));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 F12] only a record's copy constructor is skipped: the one public "
                        + "constructor of a class that takes its own type binds its member")]
    public void A_class_constructor_that_takes_its_own_type_binds()
    {
        Assert.Equal(["other", "s2"], Described(UnusableJsonLite.Value, "Selfish"));
        Assert.Equal(["Other", "S2"], Described(UnusableStj.Value, "Selfish"));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 F12] [JsonLiteConstructor] marks the constructor json.lite calls, and a "
                        + "copy constructor of a record is not one the codec chooses")]
    public async Task The_json_lite_marker_and_the_record_copy_constructor()
    {
        var assembly = AuthOpenApiRuntime.Build(LiteOnly);

        var lite = await AuthOpenApiRuntime.Call(assembly, "lite", "POST", "{\"f1\":7,\"f2\":7,\"f3\":7}");
        var copying = await AuthOpenApiRuntime.Call(assembly, "copying", "POST", "{\"m1\":7,\"m2\":7}");

        Assert.Equal((200, "F1=0|F2=7|F3=7"), lite);
        Assert.Equal(["f2", "f3"], Documented(assembly, "Lite"));
        Assert.Equal((200, "M1=7|M2=7"), copying);
        Assert.Equal(["m1", "m2"], Documented(assembly, "Copying"));
    }
}
