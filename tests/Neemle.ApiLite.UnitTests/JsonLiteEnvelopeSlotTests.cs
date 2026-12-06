using System.Text.Json;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-60 (TL 803 F7.1): the outputSchema of an [McpEnvelope] reads the ignore attributes of an override chain the way
// the codec does (json.lite 0.1.1: the most derived declaration that carries one decides, an unreadable Condition
// carries none), so the schema lists what the codec writes.
[Trait("Layer", "Unit")]
public sealed class JsonLiteEnvelopeSlotTests
{
    private const string Header = """
        #nullable enable
        using System; using System.Collections.Generic; using System.Text.Json.Serialization; using Neemle.ApiLite;
        namespace Wire
        {
            public sealed class HideAttribute : Attribute
            {
                public object? Condition { get; set; }
            }
            public class Base
            {
                [JsonIgnore] public virtual int Dropped { get; init; }
                public virtual int Shown { get; init; }
                [JsonIgnore] public virtual int Revived { get; init; }
                [JsonIgnore] public virtual int Deferred { get; init; }
            }
        """;

    // The schema of the envelope and the names the generated codec of the same type writes for it.
    private static (JsonElement Schema, string[] Written) Build(string envelope)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "EnvelopeSlots", Header + envelope + "}", GeneratorCompileHarness.PlatformReferences());
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var settings = new McpSchemaSettings(
            MapProse.Default, [.. WireMembers.DefaultIgnoreNames, "Wire.HideAttribute"]);
        var schema = McpEnvelopeSchema.Build(
            compilation, new Dictionary<SyntaxTree, SemanticModel>(), settings,
            compilation.GetTypeByMetadataName("Wire.Env")!, out var error);
        Assert.Equal("", error);
        return (JsonDocument.Parse("{" + schema + "}").RootElement, CodecNames(compilation));
    }

    // Every name the codec's writer for Wire.Env writes: WritePropertyName("x") in the body of W_Wire_Env_*.
    private static string[] CodecNames(Microsoft.CodeAnalysis.CSharp.CSharpCompilation compilation)
    {
        var properties = new BuildProperties(new Dictionary<string, string>
        {
            ["build_property.JsonLiteIgnoreAttributes"] = "Wire.HideAttribute",
        });
        var run = GeneratorCompileHarness.Run(
            compilation, properties, new JsonCodecGenerator(), new SeenMembersGenerator());
        var body = GeneratedText.Method(run.Text("ApiLite.JsonCodecs.g.cs"), "W_Wire_Env_");
        Assert.NotEmpty(body);
        return [.. body.Select((t, i) => (t, i))
            .Where(x => x.t.Text == "WritePropertyName" && body[x.i + 2].Kind == CodeToken.Kinds.String)
            .Select(x => body[x.i + 2].Text.Trim('"')).Order(StringComparer.Ordinal)];
    }

    private static string[] Names(JsonElement schema) =>
        [.. schema.GetProperty("properties").EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)];

    private static string[] Required(JsonElement schema) =>
        [.. schema.GetProperty("required").EnumerateArray().Select(e => e.GetString()!).Order(StringComparer.Ordinal)];

    [Fact(DisplayName = "an override chain is one slot in the schema: the base's Always reaches an override with no "
                        + "attribute or an unreadable Condition, a Never on the override keeps the member, an "
                        + "Always on the override drops one the base keeps")]
    public void The_schema_reads_the_slot_as_the_codec_does()
    {
        var (schema, written) = Build("""
            [McpEnvelope]
            public sealed class Env : Base
            {
                public override int Dropped { get; init; }
                [JsonIgnore] public override int Shown { get; init; }
                [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public override int Revived { get; init; }
                [Hide(Condition = null)] public override int Deferred { get; init; }
                public int Own { get; init; }
            }
            """);

        Assert.Equal(["own", "revived"], Names(schema));
        Assert.Equal(["own", "revived"], Required(schema));
        Assert.Equal(written, Names(schema));
    }

    [Fact(DisplayName = "an unreadable Condition with no other declaration keeps the member in the schema, as the "
                        + "codec does")]
    public void An_unreadable_condition_keeps_the_member_in_the_schema()
    {
        var (schema, written) = Build("""
            [McpEnvelope]
            public sealed class Env { [Hide(Condition = null)] public int Kept { get; init; } }
            """);

        Assert.Equal(["kept"], Names(schema));
        Assert.Equal(["kept"], Required(schema));
        Assert.Equal(written, Names(schema));
    }
}
