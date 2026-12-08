using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-60 (803 round 2, D1 and D2): the schema of an [McpEnvelope] and the manifest of the members describe the JSON
// path the build serves. json.lite folds an override chain into one slot (the most derived ignore attribute decides,
// the root declaration names it); System.Text.Json reads the declaration a property is. Each row compares the keys
// the schema lists with the keys the real serializer of the path writes, so a schema can only pass by agreeing with it.
[Trait("Layer", "Unit")]
public sealed class PerDeclarationPolicyTests
{
    private const string Stj = "stj";
    private const string Lite = "jsonlite";

    private const string Usings = """
        using System.Text.Json;
        using System.Text.Json.Serialization;
        using System.Text.Json.Serialization.Metadata;
        using Neemle.ApiLite;
        """;

    private const string StjWrite = """
        public static string Write() => JsonSerializer.Serialize(new Envelope { Sentinel = 7, Value = 42 },
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
            });
        """;

    private const string LiteWrite =
        "public static string Write() => JsonLiteHttp.ToJson(new Envelope { Sentinel = 7, Value = 42 });";

    private const string Peer =
        "namespace Wire { public sealed partial class Envelope { public override int Value { get; set; } } }";

    private const string Ignored = "[JsonIgnore] public virtual int Value { get; set; }";
    private const string Plain = "public virtual int Value { get; set; }";
    private const string Named = "[JsonPropertyName(\"root_name\")] public virtual int Value { get; set; }";

    private static BuildProperties Props(string json) => json == Stj
        ? new BuildProperties(new Dictionary<string, string> { ["build_property.ApiLiteJson"] = Stj })
        : BuildProperties.None;

    private static string Source(string json, string parent, string envelope, string partial = "") =>
        Usings + "\nnamespace Wire\n{\n public class Parent { " + parent + " }\n [McpEnvelope]\n public sealed "
        + partial + "class Envelope : Parent { public int Sentinel { get; set; } " + envelope + " }\n"
        + " public static class Probe { " + (json == Stj ? StjWrite : LiteWrite) + " }\n}\n";

    private static GeneratorCompileHarness.Outcome Generate(
        string json, string source, params IIncrementalGenerator[] more)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "PerDeclaration", source, GeneratorCompileHarness.PlatformReferences());
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        IIncrementalGenerator[] generators = json == Stj
            ? [new SeenMembersGenerator(), .. more]
            : [new JsonCodecGenerator(), new SeenMembersGenerator(), .. more];
        var built = GeneratorCompileHarness.Run(compilation, Props(json), generators);
        Assert.All(built.Result.Results, r => Assert.Null(r.Exception));
        Assert.Empty(built.Output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        return built;
    }

    private static string[] Keys(JsonElement element) =>
        [.. element.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)];

    private static string[] Written(GeneratorCompileHarness.Outcome built)
    {
        var probe = GeneratorCompileHarness.EmitAndLoad(built).GetType("Wire.Probe", true)!;
        using var json = JsonDocument.Parse((string)probe.GetMethod("Write")!.Invoke(null, null)!);
        return Keys(json.RootElement);
    }

    private static (string[] Properties, string[] Required) Schema(string json, Compilation compilation)
    {
        var settings = new McpSchemaSettings("", ApiLiteBindings.From(Props(json).GlobalOptions).IgnoreNames);
        var fragment = McpEnvelopeSchema.Build(
            compilation, new Dictionary<SyntaxTree, SemanticModel>(), settings,
            compilation.GetTypeByMetadataName("Wire.Envelope")!, out var error);
        Assert.True(fragment is not null, error);
        using var schema = JsonDocument.Parse("{" + fragment + "}");
        var required = schema.RootElement.GetProperty("required").EnumerateArray().Select(e => e.GetString()!);
        return (Keys(schema.RootElement.GetProperty("properties")), [.. required.Order(StringComparer.Ordinal)]);
    }

    [Theory(DisplayName = "the schema lists the keys the serializer of the build's JSON path writes, for an override "
                          + "that is ignored, named, reactivated or ignored again")]
    [InlineData(Stj, Ignored, "public override int Value { get; set; }", "sentinel,value")]
    [InlineData(Lite, Ignored, "public override int Value { get; set; }", "sentinel")]
    [InlineData(Lite, Named, "public override int Value { get; set; }", "root_name,sentinel")]
    [InlineData(Lite, Plain, "[JsonPropertyName(\"own_name\")] public override int Value { get; set; }",
        "sentinel,value")]
    [InlineData(Lite, Named, "[JsonPropertyName(\"own_name\")] public override int Value { get; set; }",
        "root_name,sentinel")]
    [InlineData(Stj, "[JsonIgnore] [JsonPropertyName(\"root_name\")] public virtual int Value { get; set; }",
        "[JsonIgnore(Condition = JsonIgnoreCondition.Never)] public override int Value { get; set; }",
        "sentinel,value")]
    [InlineData(Lite, "[JsonIgnore] [JsonPropertyName(\"root_name\")] public virtual int Value { get; set; }",
        "[JsonIgnore(Condition = JsonIgnoreCondition.Never)] public override int Value { get; set; }",
        "root_name,sentinel")]
    [InlineData(Stj, Plain, "[JsonIgnore] public override int Value { get; set; }", "sentinel")]
    [InlineData(Lite, Plain, "[JsonIgnore] public override int Value { get; set; }", "sentinel")]
    public void The_schema_agrees_with_the_serializer_of_its_path(
        string json, string parent, string envelope, string keys)
    {
        var built = Generate(json, Source(json, parent, envelope));
        var expected = keys.Split(',');
        Assert.Equal(expected, Written(built));
        var (properties, required) = Schema(json, built.Output);
        Assert.Equal(expected, properties);
        Assert.Equal(expected, required);
    }

    [Fact(DisplayName = "under stj the schema names an override by its own attribute, as the serializer does (which "
                        + "also writes the base member it overrides under its own name)")]
    public void The_stj_schema_names_an_override_by_its_own_attribute()
    {
        const string envelope = "[JsonPropertyName(\"own_name\")] public override int Value { get; set; }";
        var built = Generate(Stj, Source(Stj, Plain, envelope));
        Assert.Contains("own_name", Written(built));
        Assert.Equal(["own_name", "sentinel"], Schema(Stj, built.Output).Properties);
    }

    [Theory(DisplayName = "the manifest says the lists were made per declaration only under stj and only where a "
                          + "partial type inherits a member the ignore attribute drops and a peer can override "
                          + "(a property that is not virtual, abstract or an override has none)")]
    [InlineData(Stj, Ignored, "partial ", true)]
    [InlineData(Stj, Ignored, "", false)]
    [InlineData(Stj, Plain, "partial ", false)]
    [InlineData(Stj, "[JsonIgnore] public int Value { get; set; }", "partial ", false)]
    [InlineData(Lite, Ignored, "partial ", false)]
    public void The_manifest_names_the_path_where_a_peer_can_change_it(
        string json, string parent, string partial, bool named)
    {
        var built = Generate(json, Source(json, parent, "", partial));
        var text = built.Text(SeenMembersGenerator.HintName);
        Assert.Contains(SeenMembers.Key(built.Output.GetTypeByMetadataName("Wire.Envelope")!), text);
        Assert.Equal(named, text.Contains(SeenMembers.PerDeclarationKey, StringComparison.Ordinal));
    }

    [Theory(DisplayName = "a peer's override of a member its base ignores is reported under stj, where it is written, "
                          + "and not under json.lite, where the slot stays ignored")]
    [InlineData(Stj, true)]
    [InlineData(Lite, false)]
    public void A_peer_added_override_is_reported_where_the_path_writes_it(string json, bool reported)
    {
        var source = Source(json, Ignored, "", "partial ");
        var built = Generate(json, source, new PeerTestDoubles.TextGenerator(Peer, "PeerOverride.g.cs"));
        if (json == Stj) Assert.Equal(["sentinel", "value"], Written(built));
        var reports = PeerTestDoubles.Analyze(built.Output, new PeerAddedMemberAnalyzer());
        Assert.DoesNotContain(reports, d => d.Id == "AD0001");
        var added = reports.Where(d => d.Id == PeerAddedMemberAnalyzer.Id && d.GetMessage().Contains("Value"));
        Assert.Equal(reported, added.Any());
    }
}
